mod app;
mod media;

use clap::Parser;
use std::path::PathBuf;

#[derive(Debug, Parser)]
#[command(name = "reelix", version, about = "A lightweight desktop video player")]
struct Args {
    /// Video file or folder to open at startup
    path: Option<PathBuf>,
}

fn main() -> eframe::Result {
    let args = Args::parse();
    let options = eframe::NativeOptions {
        viewport: eframe::egui::ViewportBuilder::default()
            .with_inner_size([960.0, 640.0])
            .with_min_inner_size([520.0, 360.0]),
        ..Default::default()
    };

    eframe::run_native(
        "Reelix",
        options,
        Box::new(move |cc| Ok(Box::new(app::ReelixApp::new(cc, args.path)))),
    )
}
