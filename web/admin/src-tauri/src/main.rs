#![windows_subsystem = "windows"]

use std::{os::windows::process::CommandExt, path::Path, process::Command};
use tauri::Manager;

const NO_WINDOW: u32 = 0x08000000;

fn repository() -> &'static Path {
    Path::new(env!("CARGO_MANIFEST_DIR"))
        .ancestors()
        .nth(3)
        .unwrap()
}

#[tauri::command]
async fn open_release_manager() -> Result<(), String> {
    tauri::async_runtime::spawn_blocking(|| {
        let root = repository();
        let target = root.join("web/admin/src-tauri/target");
        let output = target.join("manager");
        let temp = target.join("nuget");
        std::fs::create_dir_all(&temp).map_err(|error| error.to_string())?;
        let build = Command::new("dotnet")
            .current_dir(root)
            .env("TEMP", &temp)
            .env("TMP", &temp)
            .args([
                "build", "-m:1", "-nr:false",
                "release-manager/VectorAnimationEngine.ReleaseManager.csproj",
                "--artifacts-path",
            ])
            .arg(&output)
            .creation_flags(NO_WINDOW)
            .status()
            .map_err(|error| error.to_string())?;
        if !build.success() {
            return Err(format!("发布管理器构建失败（{build}），请检查 .NET SDK 和项目依赖。"));
        }
        let manager = output.join("bin/VectorAnimationEngine.ReleaseManager/debug/VectorAnimationEngine.ReleaseManager.exe");
        let status = Command::new(manager)
            .current_dir(root)
            .arg(root)
            .creation_flags(NO_WINDOW)
            .status()
            .map_err(|error| error.to_string())?;
        if status.success() {
            Ok(())
        } else {
            Err(format!(
                "发布管理器退出异常（{status}），请检查 .NET SDK 和项目构建。"
            ))
        }
    })
    .await
    .map_err(|error| error.to_string())?
}

// Fetch only public release metadata, without the portal session or arbitrary URLs.
#[tauri::command]
async fn github_downloads() -> Result<std::collections::BTreeMap<String, u64>, String> {
    const REPO: &str = "AlanFEVM/Vector-2D-Animation-Engine";
    let unavailable = || "GitHub 下载量暂不可用".to_owned();
    let timeout = std::time::Duration::from_secs(12);
    let deadline = std::time::Instant::now() + timeout;
    let client = reqwest::Client::builder()
        .user_agent("Vector2D-Admin")
        .redirect(reqwest::redirect::Policy::none())
        .build()
        .map_err(|_| unavailable())?;
    let mut counts = std::collections::BTreeMap::new();
    for page in 1..=10 {
        let remaining = deadline
            .checked_duration_since(std::time::Instant::now())
            .ok_or_else(unavailable)?;
        let response = client
            .get(format!(
                "https://api.github.com/repos/{REPO}/releases?per_page=100&page={page}"
            ))
            .timeout(remaining)
            .send()
            .await
            .map_err(|_| unavailable())?;
        if !response.status().is_success() {
            return Err(unavailable());
        }
        let next = response
            .headers()
            .get("link")
            .and_then(|v| v.to_str().ok())
            .is_some_and(|links| links.contains("rel=\"next\""));
        let releases: Vec<serde_json::Value> = response.json().await.map_err(|_| unavailable())?;
        for release in releases {
            if release["draft"] != false || release["prerelease"] != false {
                continue;
            }
            let Some(version) = release["tag_name"]
                .as_str()
                .and_then(|tag| tag.strip_prefix('v'))
            else {
                continue;
            };
            let url = format!("https://github.com/{REPO}/releases/download/v{version}/VectorAnimationEngine-{version}-win-x64.exe");
            if let Some(assets) = release["assets"].as_array() {
                for asset in assets {
                    if asset["state"] == "uploaded" && asset["browser_download_url"] == url {
                        if let Some(count) = asset["download_count"].as_u64() {
                            counts.insert(url.clone(), count);
                        }
                    }
                }
            }
        }
        if !next {
            break;
        }
    }
    Ok(counts)
}

fn main() {
    tauri::Builder::default()
        .plugin(tauri_plugin_single_instance::init(|app, _, _| {
            if let Some(window) = app.get_webview_window("main") {
                let _ = window.unminimize();
                let _ = window.set_focus();
            }
        }))
        .setup(|app| {
            let config = &app.config().app.windows[0];
            let profile = repository().join("web/admin/.webview");
            tauri::WebviewWindowBuilder::from_config(app, config)?
                .data_directory(profile)
                .build()?;
            Ok(())
        })
        .invoke_handler(tauri::generate_handler![open_release_manager, github_downloads])
        .run(tauri::generate_context!())
        .expect("无法启动 Vector 2D 管理后台");
}
