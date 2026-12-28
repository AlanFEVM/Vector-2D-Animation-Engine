// SPDX-License-Identifier: GPL-3.0-or-later
use q0s_format::{
    raster::{active_placement_states_with, LayerTimeline},
    shape_tween::project_layer_morph,
    transform::Affine,
    v2::{Asset, Layer, LayerKey, LibraryItemReference, ProjectV2, Target, VectorAsset},
};
use serde_json::{json, Value};
use std::{
    collections::HashMap,
    fmt::Write as _,
    io::{self, Write},
    path::PathBuf,
};

type Result<T> = std::result::Result<T, Box<dyn std::error::Error>>;

// Protocol v2: length-prefixed UTF-8 JSON, then straight RGBA for bitmaps
// or pointCount little-endian (f32 x, f32 y, u8 type) tuples for vector assets.
// Type 0 starts a figure, 1 is a line, 3 occurs in cubic triples, bit 7 closes.
// Morph drawings remain inline in their layer record.
fn record(out: &mut impl Write, value: Value) -> Result<()> {
    let bytes = serde_json::to_vec(&value)?;
    if bytes.len() > 64 * 1024 * 1024 {
        return Err("record exceeds 64 MiB".into());
    }
    out.write_all(&(bytes.len() as u32).to_le_bytes())?;
    out.write_all(&bytes)?;
    Ok(())
}

fn geometry(vector: &VectorAsset, bytes: &mut Vec<u8>) -> Result<()> {
    bytes.clear();
    let point = |bytes: &mut Vec<u8>, x: f32, y: f32, kind: u8| -> Result<()> {
        if bytes.len() + 9 > 64 * 1024 * 1024 || !x.is_finite() || !y.is_finite() {
            return Err("invalid or oversized vector geometry".into());
        }
        bytes.extend_from_slice(&x.to_le_bytes());
        bytes.extend_from_slice(&y.to_le_bytes());
        bytes.push(kind);
        Ok(())
    };
    for path in &vector.paths {
        let Some(first) = path.anchors.first() else {
            continue;
        };
        let start = bytes.len();
        point(bytes, first.point.x, first.point.y, 0)?;
        let mut prev = first;
        for next in path
            .anchors
            .iter()
            .skip(1)
            .chain(path.closed.then_some(first))
        {
            if prev.out_handle.is_some() || next.in_handle.is_some() {
                let a = prev.out_handle.unwrap_or(prev.point);
                let b = next.in_handle.unwrap_or(next.point);
                point(bytes, a.x, a.y, 3)?;
                point(bytes, b.x, b.y, 3)?;
                point(bytes, next.point.x, next.point.y, 3)?;
            } else if !std::ptr::eq(next, first) {
                point(bytes, next.point.x, next.point.y, 1)?;
            }
            prev = next;
        }
        if bytes.len() == start + 9 {
            bytes.truncate(start);
        } else if path.closed {
            *bytes.last_mut().unwrap() |= 0x80;
        }
    }
    Ok(())
}

fn drawing(vector: &VectorAsset) -> Value {
    let mut d = String::new();
    for path in &vector.paths {
        let Some(first) = path.anchors.first() else {
            continue;
        };
        write!(d, "M{} {}", first.point.x, first.point.y).unwrap();
        let mut prev = first;
        for next in path
            .anchors
            .iter()
            .skip(1)
            .chain(path.closed.then_some(first))
        {
            if prev.out_handle.is_some() || next.in_handle.is_some() {
                let a = prev.out_handle.unwrap_or(prev.point);
                let b = next.in_handle.unwrap_or(next.point);
                write!(
                    d,
                    "C{} {} {} {} {} {}",
                    a.x, a.y, b.x, b.y, next.point.x, next.point.y
                )
                .unwrap();
            } else if !std::ptr::eq(next, first) {
                write!(d, "L{} {}", next.point.x, next.point.y).unwrap();
            }
            prev = next;
        }
        if path.closed {
            d.push('Z');
        }
    }
    json!({"d":d, "fill":vector.fill, "stroke":vector.stroke})
}

fn layer_data(
    p: &ProjectV2,
    owner: u16,
    layer: &Layer,
    durations: &HashMap<u16, u16>,
    remaining: &mut usize,
) -> Result<Value> {
    let meta = p
        .layer_metadata
        .get(&LayerKey::new(owner, layer.layer_id))
        .copied()
        .unwrap_or_default();
    let limit = layer
        .timeline_frame_count
        .unwrap_or(durations[&owner])
        .min(durations[&owner]);
    let mut keys = layer.keyframe_frames();
    keys.retain(|k| *k < limit);
    keys.push(limit);
    let clock = LayerTimeline::new(layer);
    let camera = p.is_scene_root(owner) && p.camera_on(owner);
    // The q0s model keeps one glow per placement. Let the host recover the
    // original ordered stack without inferring identity from sampled geometry.
    // Use the same per-key, same-target occurrence rule as LayerTimeline.
    let mut counts = HashMap::<(u16, u16), usize>::new();
    let mut slots = Vec::new();
    if layer.placements.iter().any(|x| x.fx.glow.is_some()) {
        for item in &layer.placements {
            let slot = if let Target::Q0rg(id) = item.target {
                let count = counts.entry((item.frame, id)).or_default();
                *count += 1;
                *count - 1
            } else {
                0
            };
            slots.push(slot);
        }
    }
    let mut frames = Vec::new();
    for span in keys.windows(2) {
        let (start, end) = (span[0], span[1]);
        let sample = camera
            || layer
                .placements
                .iter()
                .any(|x| x.frame == start && x.tween.to_frame().is_some());
        let step_end = if sample { end } else { start + 1 };
        for frame in start..step_end {
            let until = if sample { frame + 1 } else { end };
            let morph = project_layer_morph(p, layer, frame);
            let mut items = Vec::new();
            for active in active_placement_states_with(layer, frame, &clock)
                .into_iter()
                .rev()
            {
                let item = &layer.placements[active.index];
                let mut affine = Affine::from_transform(active.transform);
                if camera {
                    affine = Affine::compose(p.camera_affine_in(owner, frame), affine);
                }
                let (id, symbol) = match item.target {
                    Target::Asset(id) => (id, false),
                    Target::Q0rg(id) => (id, true),
                };
                let mut local = Vec::new();
                if symbol {
                    let count = *durations.get(&id).ok_or("missing symbol")?;
                    if count > 1 {
                        for t in frame..until {
                            local.push(active.fx.q0rg_playback.resolve(
                                t,
                                active.playback_start_frame,
                                count,
                            ));
                        }
                    }
                }
                *remaining = remaining
                    .checked_sub(local.len().max(1))
                    .ok_or("too many animation states")?;
                let vectors = morph
                    .as_ref()
                    .and_then(|m| m.for_placement(active.index))
                    .map(|v| v.iter().map(drawing).collect::<Vec<_>>());
                let mut record = json!({"id":id,"symbol":symbol,"local":local,"matrix":affine,
                                        "fx":active.fx,"morph":vectors});
                if symbol && active.fx.glow.is_some() {
                    let slot = slots[active.index];
                    let mut source = json!({"key": item.frame, "slot": slot,
                                            "count": counts[&(item.frame, id)]});
                    if let Some(to) = item.tween.to_frame().filter(|&to| {
                        !item.tween.is_shape()
                            && (frame > item.frame || item.fx.glow.is_none())
                            && to > frame
                    }) {
                        if let Some(&count) = counts.get(&(to, id)).filter(|&&n| slot < n) {
                            let t = f32::from(frame - item.frame) / f32::from(to - item.frame);
                            source["to"] = json!(to);
                            source["endCount"] = json!(count);
                            source["t"] = json!(item.tween.easing().sample(t));
                        }
                    }
                    record["glowSource"] = source;
                }
                items.push(record);
            }
            frames.push(json!({"start":frame,"end":until,"items":items}));
        }
    }
    Ok(json!({"id":layer.layer_id,"name":layer.name,"meta":meta,"frames":frames}))
}

fn run() -> Result<()> {
    let path = PathBuf::from(std::env::args_os().nth(1).ok_or("missing .fla path")?);
    if !path
        .extension()
        .is_some_and(|s| s.eq_ignore_ascii_case("fla"))
    {
        return Err("expected .fla".into());
    }
    let imported = q0fla::import_path(&path)?;
    let p = &imported.project;
    let scenes = p.scenes();
    let mut durations = HashMap::new();
    let mut timelines = Vec::new();
    for q in &p.q0rgs {
        if !(1..=10000).contains(&q.frame_count)
            || durations.insert(q.q0rg_id, q.frame_count).is_some()
        {
            return Err("invalid timeline duration or duplicate id".into());
        }
        timelines.push(
            json!({"id":q.q0rg_id,"name":q.name,"duration":q.frame_count,"layers":q.layers.len(),
                   "folder":p.runtime.library_item_folders.get(&LibraryItemReference::Q0rg(q.q0rg_id))}),
        );
    }
    let mut out = io::BufWriter::new(io::stdout().lock());
    record(
        &mut out,
        json!({"version":2,"source":imported.report.source_kind,"warnings":imported.report.warnings,
        "missingFonts":imported.missing_fonts().iter().map(|f| &f.name).collect::<Vec<_>>(),
        "media":!p.audio_clips.is_empty() || p.assets.iter().any(|a|matches!(a,Asset::Q0v(_))),
        "meta":p.meta,"scenes":scenes,"timelines":timelines,"folders":p.runtime.library_folders,
        "assets":p.assets.iter().filter(|a|matches!(a,Asset::Vector(_)|Asset::Bitmap(_))).count()}),
    )?;
    let mut buffer = Vec::new();
    for asset in &p.assets {
        let id = asset.id();
        match asset {
            Asset::Bitmap(b) => {
                record(
                    &mut out,
                    json!({"id":id,"name":p.asset_names.get(&id),"width":b.width,"height":b.height,
                           "folder":p.runtime.library_item_folders.get(&LibraryItemReference::Asset(id))}),
                )?;
                out.write_all(&b.rgba)?;
            }
            Asset::Vector(v) => {
                let gradient = p
                    .asset_appearances
                    .get(&id)
                    .and_then(|a| a.fill_gradient.as_ref());
                geometry(v, &mut buffer)?;
                record(
                    &mut out,
                    json!({"id":id,"vector":{"pointCount":buffer.len()/9,
                            "fill":v.fill,"stroke":v.stroke},"gradient":gradient}),
                )?;
                out.write_all(&buffer)?;
            }
            _ => {}
        }
    }
    let mut remaining = 500_000;
    // Build symbols before scene masks need to evaluate their contents.
    for roots in [false, true] {
        for q in p
            .q0rgs
            .iter()
            .filter(|q| p.is_scene_root(q.q0rg_id) == roots)
        {
            for layer in q.layers.iter().rev() {
                record(
                    &mut out,
                    layer_data(p, q.q0rg_id, layer, &durations, &mut remaining)?,
                )?;
            }
        }
    }
    out.flush()?;
    Ok(())
}

fn main() {
    if let Err(error) = run() {
        eprintln!("q0fla: {error}");
        std::process::exit(1);
    }
}
