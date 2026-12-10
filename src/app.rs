use crate::media::{
    matching_subtitle, playlist_for_path, position_store_path, PositionStore,
};
use eframe::egui;
use gstreamer as gst;
use gstreamer::prelude::*;
use gstreamer_app as gst_app;
use gstreamer_video as gst_video;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};

struct VideoFrame {
    width: usize,
    height: usize,
    pixels: Vec<u8>,
}

struct Playback {
    playbin: gst::Element,
    bus: gst::Bus,
    frame: Arc<Mutex<Option<(u64, VideoFrame)>>>,
    pending_resume_ns: Option<u64>,
}

impl Playback {
    fn open(path: &Path, resume_at_ns: u64) -> Result<Self, String> {
        gst::init().map_err(|error| format!("Could not initialize GStreamer: {error}"))?;
        let playbin = gst::ElementFactory::make("playbin")
            .build()
            .map_err(|error| format!("Could not create GStreamer player: {error}"))?;
        let caps = gst::Caps::builder("video/x-raw")
            .field("format", "RGB")
            .build();
        let sink = gst_app::AppSink::builder().caps(&caps).build();
        let frame = Arc::new(Mutex::new(None));
        let callback_frame = Arc::clone(&frame);
        let sequence = Arc::new(AtomicU64::new(0));
        let callback_sequence = Arc::clone(&sequence);

        sink.set_callbacks(
            gst_app::AppSinkCallbacks::builder()
                .new_sample(move |sink| {
                    let sample = sink.pull_sample()?;
                    let caps = sample.caps().ok_or(gst::FlowError::NotNegotiated)?;
                    let info = gst_video::VideoInfo::from_caps(caps)
                        .map_err(|_| gst::FlowError::NotNegotiated)?;
                    let buffer = sample.buffer().ok_or(gst::FlowError::Error)?;
                    let map = buffer
                        .map_readable()
                        .map_err(|_| gst::FlowError::Error)?;
                    let width = info.width() as usize;
                    let height = info.height() as usize;
                    let row_bytes = width * 3;
                    let stride = info.stride()[0] as usize;
                    let mut pixels = Vec::with_capacity(row_bytes * height);
                    for row in 0..height {
                        let start = row * stride;
                        let end = start + row_bytes;
                        if end > map.as_slice().len() {
                            return Err(gst::FlowError::Error);
                        }
                        pixels.extend_from_slice(&map.as_slice()[start..end]);
                    }
                    let version = callback_sequence.fetch_add(1, Ordering::Relaxed) + 1;
                    *callback_frame.lock().map_err(|_| gst::FlowError::Error)? =
                        Some((version, VideoFrame { width, height, pixels }));
                    Ok(gst::FlowSuccess::Ok)
                })
                .build(),
        );

        playbin.set_property("video-sink", &sink);
        let absolute_path = path
            .canonicalize()
            .map_err(|error| format!("Could not access {}: {error}", path.display()))?;
        let uri = gst::glib::filename_to_uri(&absolute_path)
            .map_err(|error| format!("Could not open {}: {error}", path.display()))?;
        playbin.set_property("uri", uri.as_str());
        if let Some(subtitle) = matching_subtitle(path) {
            let subtitle_path = subtitle.canonicalize().unwrap_or(subtitle);
            if let Ok(subtitle_uri) = gst::glib::filename_to_uri(&subtitle_path) {
                playbin.set_property("suburi", subtitle_uri.as_str());
            }
        }

        let bus = playbin
            .bus()
            .ok_or_else(|| "The GStreamer player did not provide a message bus".to_owned())?;
        playbin
            .set_state(gst::State::Playing)
            .map_err(|error| format!("Could not start playback: {error}"))?;
        Ok(Self {
            playbin,
            bus,
            frame,
            pending_resume_ns: (resume_at_ns > 0).then_some(resume_at_ns),
        })
    }

    fn position(&self) -> gst::ClockTime {
        self.playbin
            .query_position::<gst::ClockTime>()
            .unwrap_or(gst::ClockTime::ZERO)
    }

    fn duration(&self) -> gst::ClockTime {
        self.playbin
            .query_duration::<gst::ClockTime>()
            .unwrap_or(gst::ClockTime::ZERO)
    }

    fn seek_to(&self, position: gst::ClockTime) {
        let _ = self.playbin.seek_simple(
            gst::SeekFlags::FLUSH | gst::SeekFlags::KEY_UNIT,
            position,
        );
    }

    fn seek_by(&self, seconds: i64) {
        let duration = self.duration().nseconds();
        let current = self.position().nseconds() as i128;
        let target = (current + i128::from(seconds) * 1_000_000_000)
            .clamp(0, i128::from(duration)) as u64;
        self.seek_to(gst::ClockTime::from_nseconds(target));
    }

    fn set_rate(&self, rate: f64) {
        let position = self.position().nseconds().min(i64::MAX as u64) as i64;
        let _ = self.playbin.seek(
            rate,
            gst::SeekFlags::FLUSH | gst::SeekFlags::ACCURATE,
            gst::SeekType::Set,
            position,
            gst::SeekType::None,
            -1,
        );
    }

    fn set_playing(&self, playing: bool) -> Result<(), String> {
        self.playbin
            .set_state(if playing {
                gst::State::Playing
            } else {
                gst::State::Paused
            })
            .map(|_| ())
            .map_err(|error| format!("Could not change playback state: {error}"))
    }
}

impl Drop for Playback {
    fn drop(&mut self) {
        let _ = self.playbin.set_state(gst::State::Null);
    }
}

pub struct ReelixApp {
    playlist: Vec<PathBuf>,
    selected: usize,
    playback: Option<Playback>,
    positions: PositionStore,
    title: Option<String>,
    error: Option<String>,
    playing: bool,
    volume: f32,
    muted: bool,
    playback_rate: f64,
    fullscreen: bool,
    texture: Option<egui::TextureHandle>,
    last_frame_version: u64,
    last_position_save: Instant,
}

impl ReelixApp {
    pub fn new(_cc: &eframe::CreationContext<'_>, initial_path: Option<PathBuf>) -> Self {
        let mut app = Self {
            playlist: Vec::new(),
            selected: 0,
            playback: None,
            positions: PositionStore::load(position_store_path()),
            title: None,
            error: None,
            playing: false,
            volume: 0.8,
            muted: false,
            playback_rate: 1.0,
            fullscreen: false,
            texture: None,
            last_frame_version: 0,
            last_position_save: Instant::now(),
        };
        if let Some(path) = initial_path {
            app.open_path(path);
        }
        app
    }

    fn open_path(&mut self, path: PathBuf) {
        match playlist_for_path(&path) {
            Ok((playlist, selected)) => {
                self.save_current_position();
                self.playlist = playlist;
                self.selected = selected;
                self.load_selected();
            }
            Err(error) => self.error = Some(error),
        }
    }

    fn load_selected(&mut self) {
        let Some(path) = self.playlist.get(self.selected).cloned() else {
            return;
        };
        self.playback = None;
        self.texture = None;
        self.last_frame_version = 0;
        self.playing = false;
        self.playback_rate = 1.0;
        self.title = path.file_name().map(|name| name.to_string_lossy().into_owned());
        let resume_at = self.positions.get(&path);
        match Playback::open(&path, resume_at) {
            Ok(playback) => {
                playback.playbin.set_property("volume", f64::from(self.volume));
                playback.playbin.set_property("mute", self.muted);
                self.playback = Some(playback);
                self.playing = true;
                self.error = None;
            }
            Err(error) => self.error = Some(error),
        }
        self.last_position_save = Instant::now();
    }

    fn open_file_dialog(&mut self) {
        if let Some(path) = rfd::FileDialog::new()
            .add_filter("Video files", &["mp4", "mkv", "webm"])
            .pick_file()
        {
            self.open_path(path);
        }
    }

    fn open_folder_dialog(&mut self) {
        if let Some(path) = rfd::FileDialog::new().pick_folder() {
            self.open_path(path);
        }
    }

    fn toggle_playback(&mut self) {
        if let Some(playback) = &self.playback {
            let new_state = !self.playing;
            match playback.set_playing(new_state) {
                Ok(()) => self.playing = new_state,
                Err(error) => self.error = Some(error),
            }
        }
    }

    fn skip(&self, seconds: i64) {
        if let Some(playback) = &self.playback {
            playback.seek_by(seconds);
        }
    }

    fn seek(&self, seconds: f64) {
        if let Some(playback) = &self.playback {
            let nanoseconds = (seconds.max(0.0) * 1_000_000_000.0) as u64;
            playback.seek_to(gst::ClockTime::from_nseconds(nanoseconds));
        }
    }

    fn set_volume(&self) {
        if let Some(playback) = &self.playback {
            playback
                .playbin
                .set_property("volume", f64::from(self.volume));
            playback.playbin.set_property("mute", self.muted);
        }
    }

    fn set_rate(&mut self, rate: f64) {
        self.playback_rate = rate;
        if let Some(playback) = &self.playback {
            playback.set_rate(rate);
        }
    }

    fn change_track(&mut self, offset: isize) {
        if self.playlist.len() <= 1 {
            return;
        }
        self.save_current_position();
        let count = self.playlist.len() as isize;
        self.selected = (self.selected as isize + offset).rem_euclid(count) as usize;
        self.load_selected();
    }

    fn save_current_position(&mut self) {
        if let (Some(path), Some(playback)) = (self.playlist.get(self.selected), &self.playback) {
            self.positions.set(path, playback.position().nseconds());
            if let Err(error) = self.positions.save() {
                self.error = Some(error);
            }
        }
    }

    fn poll_bus(&mut self) {
        let Some(playback) = &mut self.playback else {
            return;
        };
        let mut playback_error = None;
        let mut reached_end = false;
        while let Some(message) = playback.bus.pop() {
            match message.view() {
                gst::MessageView::Error(error) => {
                    playback_error = Some(format!(
                        "Playback error: {}",
                        error.error()
                    ));
                }
                gst::MessageView::AsyncDone(..) => {
                    if let Some(position_ns) = playback.pending_resume_ns.take() {
                        playback.seek_to(gst::ClockTime::from_nseconds(position_ns));
                    }
                }
                gst::MessageView::Eos(..) => reached_end = true,
                _ => {}
            }
        }
        if let Some(error) = playback_error {
            self.playing = false;
            self.error = Some(error);
        } else if reached_end {
            if self.playlist.len() > 1 {
                self.change_track(1);
            } else {
                self.playing = false;
                if let Some(playback) = &self.playback {
                    let _ = playback.set_playing(false);
                }
            }
        }
    }

    fn update_video_texture(&mut self, ctx: &egui::Context) {
        let Some(playback) = &self.playback else {
            return;
        };
        let Ok(frame) = playback.frame.lock() else {
            return;
        };
        let Some((version, image)) = frame.as_ref() else {
            return;
        };
        if *version == self.last_frame_version {
            return;
        }
        let color_image = egui::ColorImage::from_rgb([image.width, image.height], &image.pixels);
        if let Some(texture) = &mut self.texture {
            texture.set(color_image, egui::TextureOptions::LINEAR);
        } else {
            self.texture = Some(ctx.load_texture(
                "reelix-video",
                color_image,
                egui::TextureOptions::LINEAR,
            ));
        }
        self.last_frame_version = *version;
    }

    fn poll_shortcuts(&mut self, ctx: &egui::Context) {
        let (space, left, right, mute, fullscreen, next, previous) = ctx.input(|input| {
            (
                input.key_pressed(egui::Key::Space),
                input.key_pressed(egui::Key::ArrowLeft),
                input.key_pressed(egui::Key::ArrowRight),
                input.key_pressed(egui::Key::M),
                input.key_pressed(egui::Key::F),
                input.key_pressed(egui::Key::N),
                input.key_pressed(egui::Key::P),
            )
        });
        if space {
            self.toggle_playback();
        }
        if left {
            self.skip(-5);
        }
        if right {
            self.skip(5);
        }
        if mute {
            self.muted = !self.muted;
            self.set_volume();
        }
        if fullscreen {
            self.fullscreen = !self.fullscreen;
            ctx.send_viewport_cmd(egui::ViewportCommand::Fullscreen(self.fullscreen));
        }
        if next {
            self.change_track(1);
        }
        if previous {
            self.change_track(-1);
        }
    }
}

impl eframe::App for ReelixApp {
    fn update(&mut self, ctx: &egui::Context, _frame: &mut eframe::Frame) {
        self.poll_shortcuts(ctx);
        self.poll_bus();
        self.update_video_texture(ctx);
        if self.last_position_save.elapsed() >= Duration::from_secs(5) {
            self.save_current_position();
            self.last_position_save = Instant::now();
        }

        let mut open_file = false;
        let mut open_folder = false;
        let mut requested_seek = None;
        let mut requested_rate = None;
        let mut toggle = false;
        let mut skip_back = false;
        let mut skip_forward = false;
        let mut previous = false;
        let mut next = false;
        egui::TopBottomPanel::top("menu").show(ctx, |ui| {
            egui::MenuBar::new().ui(ui, |ui| {
                ui.menu_button("File", |ui| {
                    if ui.button("Open file…").clicked() {
                        open_file = true;
                        ui.close();
                    }
                    if ui.button("Open folder…").clicked() {
                        open_folder = true;
                        ui.close();
                    }
                    if ui.button("Quit").clicked() {
                        ctx.send_viewport_cmd(egui::ViewportCommand::Close);
                    }
                });
                if let Some(title) = &self.title {
                    ui.separator();
                    ui.label(title);
                }
            });
        });
        if open_file {
            self.open_file_dialog();
        }
        if open_folder {
            self.open_folder_dialog();
        }

        egui::TopBottomPanel::bottom("controls").show(ctx, |ui| {
            let duration_seconds = self
                .playback
                .as_ref()
                .map(|playback| playback.duration().nseconds() as f64 / 1_000_000_000.0)
                .unwrap_or_default();
            let current_seconds = self
                .playback
                .as_ref()
                .map(|playback| playback.position().nseconds() as f64 / 1_000_000_000.0)
                .unwrap_or_default();

            ui.add_space(5.0);
            ui.horizontal(|ui| {
                ui.label(format_time(current_seconds));
                let mut seek_position = current_seconds.min(duration_seconds);
                let response = ui.add(
                    egui::Slider::new(&mut seek_position, 0.0..=duration_seconds.max(0.001))
                        .show_value(false),
                );
                if response.changed() {
                    requested_seek = Some(seek_position);
                }
                ui.label(format_time(duration_seconds));
            });

            ui.horizontal(|ui| {
                if ui.button("⏮").on_hover_text("Previous (P)").clicked() {
                    previous = true;
                }
                if ui
                    .button("−5s")
                    .on_hover_text("Back 5 seconds (Left)")
                    .clicked()
                {
                    skip_back = true;
                }
                if ui
                    .button(if self.playing { "Pause" } else { "Play" })
                    .on_hover_text("Play or pause (Space)")
                    .clicked()
                {
                    toggle = true;
                }
                if ui
                    .button("+5s")
                    .on_hover_text("Forward 5 seconds (Right)")
                    .clicked()
                {
                    skip_forward = true;
                }
                if ui.button("⏭").on_hover_text("Next (N)").clicked() {
                    next = true;
                }
                ui.separator();
                if ui
                    .button(if self.muted { "Unmute" } else { "Mute" })
                    .on_hover_text("Toggle mute (M)")
                    .clicked()
                {
                    self.muted = !self.muted;
                    self.set_volume();
                }
                if ui
                    .add(egui::Slider::new(&mut self.volume, 0.0..=1.0).show_value(false))
                    .changed()
                {
                    self.set_volume();
                }
                egui::ComboBox::from_id_salt("playback-speed")
                    .selected_text(format!("{:.2}×", self.playback_rate))
                    .show_ui(ui, |ui| {
                        for rate in [0.5, 0.75, 1.0, 1.25, 1.5, 1.75, 2.0] {
                            if ui
                                .selectable_value(
                                    &mut self.playback_rate,
                                    rate,
                                    format!("{rate:.2}×"),
                                )
                                .changed()
                            {
                                requested_rate = Some(rate);
                            }
                        }
                    });
                if ui
                    .button(if self.fullscreen { "Windowed" } else { "Fullscreen" })
                    .on_hover_text("Toggle fullscreen (F)")
                    .clicked()
                {
                    self.fullscreen = !self.fullscreen;
                    ctx.send_viewport_cmd(egui::ViewportCommand::Fullscreen(self.fullscreen));
                }
            });

            if let Some(error) = &self.error {
                ui.colored_label(egui::Color32::LIGHT_RED, error);
            }
        });

        egui::CentralPanel::default().show(ctx, |ui| {
            ui.centered_and_justified(|ui| {
                if let Some(texture) = &self.texture {
                    let available = ui.available_size();
                    let source = texture.size_vec2();
                    let scale = (available.x / source.x).min(available.y / source.y);
                    let size = source * scale;
                    ui.add(egui::Image::new((texture.id(), size)));
                } else if let Some(title) = &self.title {
                    ui.label(format!("Loading {title}…"));
                } else {
                    ui.label("Open a video file or folder to start watching.");
                }
            });
        });

        if let Some(seconds) = requested_seek {
            self.seek(seconds);
        }
        if let Some(rate) = requested_rate {
            self.set_rate(rate);
        }
        if toggle {
            self.toggle_playback();
        }
        if skip_back {
            self.skip(-5);
        }
        if skip_forward {
            self.skip(5);
        }
        if previous {
            self.change_track(-1);
        }
        if next {
            self.change_track(1);
        }

        ctx.request_repaint_after(Duration::from_millis(33));
    }
}

impl Drop for ReelixApp {
    fn drop(&mut self) {
        self.save_current_position();
    }
}

fn format_time(seconds: f64) -> String {
    let total = seconds.max(0.0) as u64;
    let hours = total / 3600;
    let minutes = (total % 3600) / 60;
    let seconds = total % 60;
    if hours > 0 {
        format!("{hours}:{minutes:02}:{seconds:02}")
    } else {
        format!("{minutes}:{seconds:02}")
    }
}
