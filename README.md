# Reelix

Reelix is a lightweight Linux desktop video player built with Rust, GStreamer, and egui.

## Features

- Open MP4, MKV, and WebM videos from the command line or **File → Open file…**.
- Open a folder as a sorted playlist; use the previous/next controls to move between videos.
- Play or pause, seek, skip five seconds, adjust volume or mute, toggle fullscreen, and choose playback speed from 0.5× to 2×.
- Automatically load a neighboring SRT subtitle with the same filename stem (for example, `movie.mkv` and `movie.srt`).
- Remember playback positions separately for each local file.
- Show playback and file errors in the player instead of exiting unexpectedly.

## Install system packages

On Debian or Ubuntu, install Rust stable (for example, with [rustup](https://rustup.rs/)) and the native development libraries and GStreamer plugins:

```sh
sudo apt update
sudo apt install build-essential pkg-config libglib2.0-dev \
  libgstreamer1.0-dev libgstreamer-plugins-base1.0-dev \
  gstreamer1.0-plugins-base gstreamer1.0-plugins-good \
  gstreamer1.0-plugins-bad gstreamer1.0-libav \
  libgtk-3-dev libxkbcommon-dev libwayland-dev libx11-dev
```

GStreamer plugins provide the media demuxers and codecs. The exact codecs available depend on the installed plugin packages and the Linux distribution.

## Build

From the repository directory:

```sh
cargo build --release
```

## Run

Open the player without a video and choose one from the File menu:

```sh
cargo run --release
```

Open a video or a folder directly:

```sh
cargo run --release -- /path/to/video.mp4
cargo run --release -- /path/to/videos/
```

## Keyboard shortcuts

| Key | Action |
| --- | --- |
| Space | Play/pause |
| Left / Right | Seek backward/forward 5 seconds |
| M | Mute/unmute |
| F | Toggle fullscreen |
| N / P | Next/previous playlist item |

Playback positions are stored in a Reelix JSON settings file under the user's platform configuration directory.
