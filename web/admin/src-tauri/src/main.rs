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
        .invoke_handler(tauri::generate_handler![open_release_manager])
        .run(tauri::generate_context!())
        .expect("无法启动 Vector 2D 管理后台");
}
