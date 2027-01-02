//! DanChannel Phase 1 Rust core.
//! Protocol + crypto + discovery + transport + streaming transfer + IPC.
//! Idle-RAM target <= 8 MiB: minimal tokio features, current-thread
//! runtime, no heavy frameworks. Measured honestly in CI (see README-AR).
#![allow(clippy::too_many_arguments)]

pub mod config;
pub mod crypto;
pub mod discovery;
pub mod ipc;
pub mod protocol;
pub mod transfer;
pub mod transport;

pub mod proto {
    include!(concat!(env!("OUT_DIR"), "/danchannel.v1.rs"));
}

use thiserror::Error;

#[derive(Debug, Error)]
pub enum CoreError {
    #[error("io: {0}")]
    Io(#[from] std::io::Error),
    #[error("config: {0}")]
    Config(String),
    #[error("protocol: {0}")]
    Protocol(String),
    #[error("crypto: {0}")]
    Crypto(String),
    #[error("path jail: {0}")]
    PathJail(String),
    #[error("transport: {0}")]
    Transport(String),
    #[error("transfer: {0}")]
    Transfer(String),
    #[error("discovery: {0}")]
    Discovery(String),
    #[error("rejected: {0}")]
    Rejected(String),
}

pub type CoreResult<T> = Result<T, CoreError>;

pub const PROTOCOL_VERSION: u32 = 1;
pub const CHUNK_SIZE: usize = 64 * 1024;
pub const MAX_FRAME_BYTES: usize = 2 * 1024 * 1024;
pub const MAX_INLINE_FILE_BYTES: u64 = 30_720;
pub const MAX_READ_TEXT_BYTES: u64 = 64 * 1024;
pub const MAX_LIST_ENTRIES: u32 = 500;
pub const DEFAULT_APPROVAL_TIMEOUT_SECS: u64 = 120;

pub fn now_unix_ms() -> i64 {
    match std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH) {
        Ok(d) => i64::try_from(d.as_millis()).unwrap_or(i64::MAX),
        Err(_) => 0,
    }
}
