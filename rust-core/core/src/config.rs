//! Config: simple `key = value` text parsed by hand (serde is not an
//! allowed dependency). Unknown keys are an error, never silently ignored.
use crate::{CoreError, CoreResult, DEFAULT_APPROVAL_TIMEOUT_SECS, MAX_LIST_ENTRIES};
use std::path::{Component, PathBuf};

#[derive(Debug, Clone)]
pub struct Config {
    pub workdir: PathBuf,
    pub owner: String,
    /// Author allowlist (case-insensitive). Owner is always included.
    pub author_allowlist: Vec<String>,
    pub approval_timeout_secs: u64,
    pub poll_secs: u64,
    pub listen_addr: String,
    pub device_name: String,
    pub max_inline_file_bytes: u64,
    pub max_read_text_bytes: u64,
    pub max_list_entries: u32,
    pub port: u16,
    pub downloads_dir: PathBuf,
    /// Paired devices: ed25519 auth fingerprints (blake3 hex) allowlist.
    pub paired_fingerprints: Vec<String>,
}

impl Default for Config {
    fn default() -> Self {
        Self {
            #[cfg(windows)]
            workdir: PathBuf::from(r"D:\DanChannel"),
            #[cfg(not(windows))]
            workdir: PathBuf::from("DanChannel"),
            owner: String::new(),
            author_allowlist: Vec::new(),
            approval_timeout_secs: DEFAULT_APPROVAL_TIMEOUT_SECS,
            poll_secs: 45,
            listen_addr: "127.0.0.1:47615".to_string(),
            device_name: "danchannel".to_string(),
            max_inline_file_bytes: crate::MAX_INLINE_FILE_BYTES,
            max_read_text_bytes: crate::MAX_READ_TEXT_BYTES,
            max_list_entries: MAX_LIST_ENTRIES,
            port: 47615,
            downloads_dir: PathBuf::from("downloads"),
            paired_fingerprints: Vec::new(),
        }
    }
}

impl Config {
    pub fn parse(text: &str) -> CoreResult<Self> {
        let mut cfg = Self::default();
        for (lineno, raw) in text.lines().enumerate() {
            let line = raw.trim();
            if line.is_empty() || line.starts_with('#') {
                continue;
            }
            let (key, value) = line.split_once('=').ok_or_else(|| {
                CoreError::Config(format!("line {}: expected key = value", lineno + 1))
            })?;
            let key = key.trim();
            let value = value.trim().trim_matches('"');
            match key {
                "workdir" => cfg.workdir = PathBuf::from(value),
                "owner" => cfg.owner = value.to_string(),
                "author_allowlist" => {
                    cfg.author_allowlist = value
                        .split(',')
                        .map(|s| s.trim().to_string())
                        .filter(|s| !s.is_empty())
                        .collect();
                }
                "approval_timeout_secs" => {
                    cfg.approval_timeout_secs = parse_u64(key, value)?;
                }
                "poll_secs" => cfg.poll_secs = parse_u64(key, value)?,
                "listen_addr" => cfg.listen_addr = value.to_string(),
                "device_name" => cfg.device_name = value.to_string(),
                "port" => {
                    cfg.port = u16::try_from(parse_u64(key, value)?)
                        .map_err(|_| CoreError::Config("port out of range".into()))?;
                }
                "downloads_dir" => cfg.downloads_dir = PathBuf::from(value),
                "paired_fingerprints" => {
                    cfg.paired_fingerprints = value
                        .split(',')
                        .map(|s| s.trim().to_ascii_lowercase())
                        .filter(|s| !s.is_empty())
                        .collect();
                }
                "max_inline_file_bytes" => cfg.max_inline_file_bytes = parse_u64(key, value)?,
                "max_read_text_bytes" => cfg.max_read_text_bytes = parse_u64(key, value)?,
                "max_list_entries" => {
                    cfg.max_list_entries = u32::try_from(parse_u64(key, value)?)
                        .map_err(|_| CoreError::Config(format!("{key}: out of range")))?;
                }
                other => {
                    return Err(CoreError::Config(format!(
                        "line {}: unknown key {other}",
                        lineno + 1
                    )))
                }
            }
        }
        if !cfg.owner.is_empty()
            && !cfg
                .author_allowlist
                .iter()
                .any(|a| a.eq_ignore_ascii_case(&cfg.owner))
        {
            cfg.author_allowlist.push(cfg.owner.clone());
        }
        cfg.validate()?;
        Ok(cfg)
    }

    pub fn load(path: &std::path::Path) -> CoreResult<Self> {
        let text = std::fs::read_to_string(path)?;
        Self::parse(&text)
    }

    pub fn validate(&self) -> CoreResult<()> {
        if self.owner.trim().is_empty() {
            return Err(CoreError::Config("owner must not be empty".into()));
        }
        if !self.workdir.is_absolute() {
            return Err(CoreError::Config("workdir must be an absolute path".into()));
        }
        // Workdir must not be a drive/filesystem root (token/state safety).
        let normal = self
            .workdir
            .components()
            .filter(|c| matches!(c, Component::Normal(_)))
            .count();
        if normal == 0 {
            return Err(CoreError::Config(
                "workdir must not be a filesystem root".into(),
            ));
        }
        if self.approval_timeout_secs == 0 || self.approval_timeout_secs > 3600 {
            return Err(CoreError::Config(
                "approval_timeout_secs must be 1..=3600".into(),
            ));
        }
        if self.max_list_entries == 0 || self.max_list_entries > MAX_LIST_ENTRIES {
            return Err(CoreError::Config(format!(
                "max_list_entries must be 1..={MAX_LIST_ENTRIES}"
            )));
        }
        if self.max_inline_file_bytes > crate::MAX_INLINE_FILE_BYTES {
            return Err(CoreError::Config(
                "max_inline_file_bytes exceeds legacy 30720 limit".into(),
            ));
        }
        Ok(())
    }

    /// Workdir must not be the script/core directory nor contain it,
    /// so token/state/identity files never enter the path jail.
    pub fn validate_against_script_dir(&self, script_dir: &std::path::Path) -> CoreResult<()> {
        let work = crate::protocol::normalize_lexical(&self.workdir);
        let script = crate::protocol::normalize_lexical(script_dir);
        if work == script || script.starts_with(&work) {
            return Err(CoreError::Config(
                "workdir must not be or contain the script directory".into(),
            ));
        }
        Ok(())
    }

    /// Paired-device fingerprint allowlist check (case-insensitive hex).
    pub fn fingerprint_paired(&self, fingerprint: &str) -> bool {
        !fingerprint.is_empty()
            && self
                .paired_fingerprints
                .iter()
                .any(|f| f.eq_ignore_ascii_case(fingerprint))
    }

    /// Author allowlist check, case-insensitive, applies to every type.
    pub fn author_allowed(&self, author: &str) -> bool {
        !author.is_empty()
            && self
                .author_allowlist
                .iter()
                .any(|a| a.eq_ignore_ascii_case(author))
    }
}

fn parse_u64(key: &str, value: &str) -> CoreResult<u64> {
    value
        .parse::<u64>()
        .map_err(|_| CoreError::Config(format!("{key}: not a non-negative integer: {value}")))
}
