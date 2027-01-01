// Keep immutable release records for auditing, but omit withdrawn builds from
// the website, update checks and release history.
export const withdrawnVersions = new Set(["0.4.3"]);
export const isListed = ({ version }) => !withdrawnVersions.has(version);
