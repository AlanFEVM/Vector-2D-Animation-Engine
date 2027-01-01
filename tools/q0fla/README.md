# V2D q0fla importer

This standalone program is licensed under GPL-3.0-or-later. See LICENSE.
It uses q0fla and q0s-format by q0s from [q0idmation v0.1.0-beta.6.3](https://github.com/q0s0id/q0idmation/tree/29b230c860d923cd8b54f972e4f3770fc5defa6d).
Cargo.lock records the exact source revisions and dependency versions.

Build with a current stable Rust MSVC toolchain and the Visual Studio C++ build tools.
Run `cargo build --locked --release --target-dir target` in this directory.
Cargo reads the local `.cargo/config.toml` here to link the x64 MSVC runtime
statically. The deployed helper needs no separate VC++ runtime installer.
The first build requires access to GitHub and crates.io. Import runs offline.

Pass one FLA pathname as the only argument. Standard output carries the binary
record stream documented in src/main.rs. Standard error carries diagnostics.
No q0editor UI, player, or frame rendering process is required.

When redistributing the binary, provide the complete corresponding source,
including this adapter, build instructions and dependencies under their applicable
licenses, and satisfy the GPL distribution requirements. A link to the upstream
repository alone does not cover this adapter.
