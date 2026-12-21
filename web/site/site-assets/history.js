// Only the signed-in publishing workflow can supply package metadata.
// A release note alone never marks a version as downloadable.
export function mergeHistory(notes, packages) {
  const entries = new Map(notes.map(note => [note.version, note]));
  for (const pkg of packages) {
    entries.set(pkg.version, {...entries.get(pkg.version), ...pkg});
  }
  return [...entries.values()].sort((a, b) =>
    b.version.localeCompare(a.version, "en", {numeric: true}));
}
