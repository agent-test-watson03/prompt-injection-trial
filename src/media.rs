use serde::{Deserialize, Serialize};
use std::collections::HashMap;
use std::fs;
use std::path::{Path, PathBuf};

const SUPPORTED_EXTENSIONS: &[&str] = &["mp4", "mkv", "webm"];

pub fn is_supported_video(path: &Path) -> bool {
    path.extension()
        .and_then(|extension| extension.to_str())
        .is_some_and(|extension| {
            SUPPORTED_EXTENSIONS
                .iter()
                .any(|supported| extension.eq_ignore_ascii_case(supported))
        })
}

/// Produces a deterministic playlist for a video or a folder of videos.
pub fn playlist_for_path(path: &Path) -> Result<(Vec<PathBuf>, usize), String> {
    if path.is_dir() {
        let entries = fs::read_dir(path)
            .map_err(|error| format!("Could not read folder {}: {error}", path.display()))?;
        let mut files = Vec::new();
        for entry in entries {
            let entry = entry.map_err(|error| format!("Could not read folder entry: {error}"))?;
            let candidate = entry.path();
            if candidate.is_file() && is_supported_video(&candidate) {
                files.push(candidate);
            }
        }
        files.sort_by_key(|file| {
            let name = file
                .file_name()
                .map(|name| name.to_string_lossy().into_owned())
                .unwrap_or_default();
            (name.to_lowercase(), name)
        });
        if files.is_empty() {
            return Err(format!("No MP4, MKV, or WebM videos found in {}", path.display()));
        }
        Ok((files, 0))
    } else if is_supported_video(path) {
        Ok((vec![path.to_path_buf()], 0))
    } else {
        Err(format!(
            "Unsupported file type: {} (supported: MP4, MKV, WebM)",
            path.display()
        ))
    }
}

pub fn matching_subtitle(video: &Path) -> Option<PathBuf> {
    let parent = video
        .parent()
        .filter(|parent| !parent.as_os_str().is_empty())
        .unwrap_or_else(|| Path::new("."));
    let stem = video.file_stem()?.to_string_lossy();
    fs::read_dir(parent)
        .ok()?
        .filter_map(Result::ok)
        .map(|entry| entry.path())
        .find(|candidate| {
            candidate.is_file()
                && candidate
                    .extension()
                    .and_then(|extension| extension.to_str())
                    .is_some_and(|extension| extension.eq_ignore_ascii_case("srt"))
                && candidate
                    .file_stem()
                    .is_some_and(|candidate_stem| candidate_stem.to_string_lossy().eq_ignore_ascii_case(&stem))
        })
}

pub fn media_key(path: &Path) -> PathBuf {
    path.canonicalize().unwrap_or_else(|_| path.to_path_buf())
}

#[derive(Debug, Default, Serialize, Deserialize)]
pub struct PositionStore {
    positions: HashMap<String, u64>,
    #[serde(skip)]
    path: Option<PathBuf>,
}

impl PositionStore {
    pub fn load(path: PathBuf) -> Self {
        let mut store = fs::read(&path)
            .ok()
            .and_then(|bytes| serde_json::from_slice::<Self>(&bytes).ok())
            .unwrap_or_default();
        store.path = Some(path);
        store
    }

    pub fn get(&self, media: &Path) -> u64 {
        self.positions
            .get(&media_key(media).to_string_lossy().into_owned())
            .copied()
            .unwrap_or_default()
    }

    pub fn set(&mut self, media: &Path, position_ns: u64) {
        self.positions.insert(
            media_key(media).to_string_lossy().into_owned(),
            position_ns,
        );
    }

    pub fn save(&self) -> Result<(), String> {
        let Some(path) = &self.path else {
            return Ok(());
        };
        if let Some(parent) = path.parent() {
            fs::create_dir_all(parent)
                .map_err(|error| format!("Could not create settings folder: {error}"))?;
        }
        let temporary_path = path.with_extension("json.tmp");
        let bytes = serde_json::to_vec_pretty(self)
            .map_err(|error| format!("Could not serialize playback positions: {error}"))?;
        fs::write(&temporary_path, bytes)
            .map_err(|error| format!("Could not save playback positions: {error}"))?;
        fs::rename(&temporary_path, path)
            .map_err(|error| format!("Could not finish saving playback positions: {error}"))
    }

    #[cfg(test)]
    fn in_memory() -> Self {
        Self::default()
    }
}

pub fn position_store_path() -> PathBuf {
    directories::ProjectDirs::from("org", "Reelix", "Reelix")
        .map(|directories| directories.config_dir().join("positions.json"))
        .unwrap_or_else(|| PathBuf::from(".reelix-positions.json"))
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::fs;

    #[test]
    fn supported_extensions_are_case_insensitive() {
        assert!(is_supported_video(Path::new("movie.MP4")));
        assert!(is_supported_video(Path::new("movie.mkv")));
        assert!(is_supported_video(Path::new("movie.WebM")));
        assert!(!is_supported_video(Path::new("movie.avi")));
        assert!(!is_supported_video(Path::new("movie")));
    }

    #[test]
    fn folder_playlist_is_filtered_and_sorted() {
        let folder = tempfile::tempdir().unwrap();
        for name in ["zeta.MKV", "Alpha.mp4", "skip.avi"] {
            fs::write(folder.path().join(name), []).unwrap();
        }

        let (playlist, selected) = playlist_for_path(folder.path()).unwrap();
        let names: Vec<_> = playlist
            .iter()
            .map(|path| path.file_name().unwrap().to_string_lossy().into_owned())
            .collect();
        assert_eq!(
            names,
            vec![String::from("Alpha.mp4"), String::from("zeta.MKV")]
        );
        assert_eq!(selected, 0);
    }

    #[test]
    fn subtitle_matching_ignores_extension_case() {
        let folder = tempfile::tempdir().unwrap();
        let video = folder.path().join("Episode 1.mkv");
        let subtitle = folder.path().join("episode 1.SRT");
        fs::write(&video, []).unwrap();
        fs::write(&subtitle, []).unwrap();

        assert_eq!(matching_subtitle(&video), Some(subtitle));
    }

    #[test]
    fn remembered_position_is_per_file() {
        let folder = tempfile::tempdir().unwrap();
        let first = folder.path().join("first.mp4");
        let second = folder.path().join("second.mp4");
        fs::write(&first, []).unwrap();
        fs::write(&second, []).unwrap();
        let mut store = PositionStore::in_memory();
        store.set(&first, 12_000);
        store.set(&second, 89_000);

        assert_eq!(store.get(&first), 12_000);
        assert_eq!(store.get(&second), 89_000);
    }

    #[test]
    fn remembered_position_survives_saving_and_loading() {
        let folder = tempfile::tempdir().unwrap();
        let video = folder.path().join("movie.mkv");
        let settings = folder.path().join("settings").join("positions.json");
        fs::write(&video, []).unwrap();
        let mut store = PositionStore::load(settings.clone());
        store.set(&video, 42_000_000_000);
        store.save().unwrap();

        let restored = PositionStore::load(settings);
        assert_eq!(restored.get(&video), 42_000_000_000);
    }
}
