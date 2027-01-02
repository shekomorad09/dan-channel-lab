//! Protocol encode/decode, validation, command hash, approval semantics,
//! path jail, filename sanitation, clipboard echo suppression.
//! Framing: 4-byte uint32 Big-Endian length prefix, Max Frame 2 MiB.
use crate::crypto::{ct_eq, to_hex};
use crate::proto::{
    envelope::Payload, Action, ApprovalDecision, ApprovalRequest, ApprovalResponse,
    ClipboardSync, CommandArgs, Envelope,
};
use crate::{CoreError, CoreResult, MAX_FRAME_BYTES, MAX_INLINE_FILE_BYTES, PROTOCOL_VERSION};
use prost::Message;
use std::collections::HashMap;
use std::path::{Component, Path, PathBuf};

pub fn encode_envelope(env: &Envelope) -> CoreResult<Vec<u8>> {
    validate_envelope(env)?;
    let bytes = env.encode_to_vec();
    if bytes.len() > MAX_FRAME_BYTES {
        return Err(CoreError::Protocol(format!(
            "frame too large: {} > {MAX_FRAME_BYTES}",
            bytes.len()
        )));
    }
    Ok(bytes)
}

/// Frame = 4-byte BE length + payload. Length is checked before any
/// allocation of the payload buffer (anti memory-exhaustion).
pub fn frame_bytes(payload: &[u8]) -> CoreResult<Vec<u8>> {
    if payload.len() > MAX_FRAME_BYTES {
        return Err(CoreError::Protocol(format!(
            "frame too large: {} > {MAX_FRAME_BYTES}",
            payload.len()
        )));
    }
    let len = u32::try_from(payload.len())
        .map_err(|_| CoreError::Protocol("frame length overflow".into()))?;
    let mut out = Vec::with_capacity(4 + payload.len());
    out.extend_from_slice(&len.to_be_bytes());
    out.extend_from_slice(payload);
    Ok(out)
}

pub fn parse_frame_len(header: [u8; 4]) -> CoreResult<usize> {
    let len = u32::from_be_bytes(header) as usize;
    if len > MAX_FRAME_BYTES {
        return Err(CoreError::Protocol(format!(
            "oversized frame rejected: {len} > {MAX_FRAME_BYTES}"
        )));
    }
    Ok(len)
}

pub fn decode_envelope(bytes: &[u8]) -> CoreResult<Envelope> {
    if bytes.len() > MAX_FRAME_BYTES {
        return Err(CoreError::Protocol(format!(
            "oversized frame rejected: {} > {MAX_FRAME_BYTES}",
            bytes.len()
        )));
    }
    let env = Envelope::decode(bytes)
        .map_err(|e| CoreError::Protocol(format!("decode failed: {e}")))?;
    validate_envelope(&env)?;
    Ok(env)
}

pub fn validate_envelope(env: &Envelope) -> CoreResult<()> {
    if env.protocol_version != PROTOCOL_VERSION {
        return Err(CoreError::Protocol(format!(
            "unsupported protocol_version {} (expected {PROTOCOL_VERSION})",
            env.protocol_version
        )));
    }
    match &env.payload {
        None => Err(CoreError::Protocol("envelope has no payload".into())),
        Some(Payload::File(f)) => {
            let att = f.attachment.as_ref();
            let size = att.map_or(0, |a| a.size);
            let transfer_id = att.map_or("", |a| a.transfer_id.as_str());
            if size == 0 && f.content.is_empty() && f.content_base64_legacy.is_empty() {
                return Err(CoreError::Protocol(
                    "empty file (0 bytes) cannot be sent".into(),
                ));
            }
            if f.content.is_empty()
                && f.content_base64_legacy.is_empty()
                && size > 0
                && transfer_id.is_empty()
            {
                return Err(CoreError::Protocol(
                    "file declares size > 0 but carries no content".into(),
                ));
            }
            if !f.content.is_empty() {
                if f.content.len() as u64 > MAX_INLINE_FILE_BYTES {
                    return Err(CoreError::Protocol(format!(
                        "inline file exceeds {MAX_INLINE_FILE_BYTES} bytes; use FileChunk"
                    )));
                }
                if size != f.content.len() as u64 {
                    return Err(CoreError::Protocol(
                        "attachment size missing or does not match content".into(),
                    ));
                }
            }
            if !f.content_base64_legacy.is_empty() {
                let decoded = base64_decoded_len(&f.content_base64_legacy)?;
                if decoded == 0 || decoded > MAX_INLINE_FILE_BYTES {
                    return Err(CoreError::Protocol(format!(
                        "legacy base64 file size {decoded} outside 1..={MAX_INLINE_FILE_BYTES}"
                    )));
                }
                if size != decoded {
                    return Err(CoreError::Protocol(
                        "attachment size missing or does not match base64 content".into(),
                    ));
                }
            }
            Ok(())
        }
        Some(Payload::Command(cmd)) => {
            if let Some(args) = &cmd.args {
                if args.depth > 8 {
                    return Err(CoreError::Protocol(
                        "tree depth exceeds maximum 8".into(),
                    ));
                }
                if args.max_results > crate::MAX_LIST_ENTRIES {
                    return Err(CoreError::Protocol(format!(
                        "max_results exceeds {}",
                        crate::MAX_LIST_ENTRIES
                    )));
                }
                let action = Action::try_from(cmd.action).unwrap_or(Action::Unknown);
                if action == Action::ReadText && !is_allowed_text_extension(&args.path) {
                    return Err(CoreError::Protocol(
                        "read-text extension not in text allowlist".into(),
                    ));
                }
            }
            Ok(())
        }
        Some(Payload::FileChunk(c)) => {
            if c.data.len() > crate::CHUNK_SIZE {
                return Err(CoreError::Protocol("chunk exceeds 64KiB".into()));
            }
            if c.chunk_blake3.len() != 32 {
                return Err(CoreError::Protocol(
                    "chunk_blake3 must be 32 bytes".into(),
                ));
            }
            Ok(())
        }
        Some(_) => Ok(()),
    }
}

pub fn action_from_str(s: &str) -> Option<Action> {
    Some(match s {
        "ping" => Action::Ping,
        "list" => Action::List,
        "tree" => Action::Tree,
        "find" => Action::Find,
        "hash" => Action::Hash,
        "diskfree" => Action::Diskfree,
        "read-text" => Action::ReadText,
        "copy" => Action::Copy,
        "move" => Action::Move,
        "delete" => Action::Delete,
        "zip" => Action::Zip,
        "file" => Action::FileReceive,
        "chat" => Action::Chat,
        "code" => Action::Code,
        _ => return None,
    })
}

pub fn action_name(action: Action) -> &'static str {
    match action {
        Action::Ping => "ping",
        Action::List => "list",
        Action::Tree => "tree",
        Action::Find => "find",
        Action::Hash => "hash",
        Action::Diskfree => "diskfree",
        Action::ReadText => "read-text",
        Action::Copy => "copy",
        Action::Move => "move",
        Action::Delete => "delete",
        Action::Zip => "zip",
        Action::FileReceive => "file",
        Action::Chat => "chat",
        Action::Code => "code",
        Action::Unknown => "unknown",
    }
}

/// Sensitive actions need explicit approval; default is reject.
pub fn action_requires_approval(action: Action) -> bool {
    matches!(
        action,
        Action::ReadText
            | Action::Copy
            | Action::Move
            | Action::Delete
            | Action::Zip
            | Action::FileReceive
    )
}

/// Deterministic canonical args text (sorted keys, full args even when
/// the approval-card display is truncated at 4000 chars).
fn push_field(out: &mut String, key: &str, value: &str) {
    // Length-prefixed key and value: field boundaries can never be
    // forged by embedded newlines/'=' inside a value (no collisions).
    out.push_str(&format!("{}:{}={}:{};", key.len(), key, value.len(), value));
}

/// Deterministic canonical args text: every key/value length-prefixed,
/// extra keys sorted. Full args even when card display is truncated.
pub fn canonical_args(args: &CommandArgs) -> String {
    let mut extra: Vec<(&String, &String)> = args.extra.iter().collect();
    extra.sort_by(|a, b| a.0.cmp(b.0));
    let mut s = String::new();
    push_field(&mut s, "path", &args.path);
    push_field(&mut s, "source", &args.source);
    push_field(&mut s, "destination", &args.destination);
    push_field(&mut s, "pattern", &args.pattern);
    push_field(&mut s, "depth", &args.depth.to_string());
    push_field(&mut s, "recursive", &args.recursive.to_string());
    push_field(&mut s, "max_results", &args.max_results.to_string());
    for (k, v) in extra {
        push_field(&mut s, &format!("extra.{k}"), v);
    }
    s
}

/// File-receive approval hash binds content hash + sanitized name + size.
pub fn file_receive_hash(
    content_blake3: &[u8],
    sanitized_name: &str,
    size: u64,
) -> [u8; 32] {
    let mut s = String::from("v1\nfile\n");
    push_field(&mut s, "content_blake3_hex", &to_hex(content_blake3));
    push_field(&mut s, "name", sanitized_name);
    push_field(&mut s, "size", &size.to_string());
    *blake3::hash(s.as_bytes()).as_bytes()
}

/// Approval-card summary truncated at 4000 chars with explicit notices;
/// returns (display, was_truncated). Hash always covers full args.
pub fn truncate_approval_summary(text: &str) -> (String, bool) {
    const LIMIT: usize = 4000;
    if text.chars().count() <= LIMIT {
        return (text.to_string(), false);
    }
    let head: String = text.chars().take(LIMIT).collect();
    (
        format!(
            "[TRUNCATED - reject unless seen in full]\n{head}\n[TRUNCATED at {LIMIT} chars]"
        ),
        true,
    )
}

/// read-text extension allowlist (legacy rule).
pub fn is_allowed_text_extension(path: &str) -> bool {
    let lower = path.to_ascii_lowercase();
    [
        ".txt", ".md", ".log", ".json", ".xml", ".csv", ".ini", ".cfg", ".toml", ".yaml",
        ".yml", ".ps1", ".bat", ".cmd", ".sh", ".rs", ".py", ".js", ".ts", ".html", ".css",
        ".c", ".h", ".cpp", ".cs",
    ]
    .iter()
    .any(|ext| lower.ends_with(ext))
}

/// Heartbeat freshness: mtime younger than 30s means window is open.
pub fn heartbeat_fresh(mtime_unix_ms: i64, now_ms: i64) -> bool {
    now_ms >= mtime_unix_ms && now_ms - mtime_unix_ms < 30_000
}

/// Validate legacy base64 and return its decoded length without
/// allocating the decoded buffer.
pub fn base64_decoded_len(text: &str) -> CoreResult<u64> {
    let bytes = text.as_bytes();
    if bytes.is_empty() || !bytes.len().is_multiple_of(4) {
        return Err(CoreError::Protocol("invalid base64 length".into()));
    }
    let mut padding = 0usize;
    for (i, b) in bytes.iter().enumerate() {
        let valid = b.is_ascii_alphanumeric() || *b == b'+' || *b == b'/';
        if *b == b'=' {
            padding += 1;
            if i < bytes.len() - 2 || padding > 2 {
                return Err(CoreError::Protocol("invalid base64 padding".into()));
            }
        } else if !valid || padding > 0 {
            return Err(CoreError::Protocol("invalid base64 character".into()));
        }
    }
    Ok((bytes.len() / 4 * 3 - padding) as u64)
}

/// commandHash = blake3("v1\n<action>\n<canonical args>").
/// Legacy used SHA-256 hex; the binding property is identical and the
/// approval echo/compare semantics are preserved.
pub fn command_hash(action: Action, args: &CommandArgs) -> [u8; 32] {
    let text = format!("v1\n{}\n{}", action_name(action), canonical_args(args));
    *blake3::hash(text.as_bytes()).as_bytes()
}

pub fn command_hash_hex(action: Action, args: &CommandArgs) -> String {
    to_hex(&command_hash(action, args))
}

/// Approval is accepted ONLY if: decision is exactly APPROVE, nonce
/// matches case-sensitively, command hash matches, and not expired.
/// Every other case (missing/mismatched/expired/unknown) is reject.
pub fn approval_accepted(
    request: &ApprovalRequest,
    response: &ApprovalResponse,
    now_ms: i64,
) -> bool {
    if response.decision != ApprovalDecision::ApprovalApprove as i32 {
        return false;
    }
    if response.nonce != request.nonce || request.nonce.is_empty() {
        return false;
    }
    if request.command_hash.len() != 32 || response.command_hash.len() != 32 {
        return false;
    }
    if !ct_eq(&request.command_hash, &response.command_hash) {
        return false;
    }
    if now_ms > request.expires_unix_ms {
        return false;
    }
    true
}

/// Fresh approval nonce from OS entropy (hex, GUID-shaped length).
pub fn new_nonce() -> CoreResult<String> {
    let mut b = [0u8; 16];
    crate::crypto::entropy_bytes(&mut b)?;
    Ok(to_hex(&b))
}

/// Clipboard echo suppression: remember the highest sequence seen per
/// origin device; a sync at or below it (including our own echo coming
/// back) is dropped. Sequence is per-origin monotonic.
#[derive(Debug, Default)]
pub struct ClipboardGuard {
    last_sequence: HashMap<String, u64>,
    own_device_id: String,
    own_sequence: u64,
}

impl ClipboardGuard {
    pub fn new(own_device_id: &str) -> Self {
        Self {
            last_sequence: HashMap::new(),
            own_device_id: own_device_id.to_string(),
            own_sequence: 0,
        }
    }

    /// Stamp an outgoing sync with the next own sequence.
    pub fn next_outgoing(&mut self) -> u64 {
        self.own_sequence += 1;
        self.last_sequence
            .insert(self.own_device_id.clone(), self.own_sequence);
        self.own_sequence
    }

    /// True if this incoming sync should be applied; false = echo/dup.
    pub fn should_apply(&mut self, sync: &ClipboardSync) -> bool {
        if sync.origin_device_id == self.own_device_id {
            return false; // our own clipboard echoed back
        }
        let last = self
            .last_sequence
            .get(&sync.origin_device_id)
            .copied()
            .unwrap_or(0);
        if sync.sequence <= last {
            return false;
        }
        self.last_sequence
            .insert(sync.origin_device_id.clone(), sync.sequence);
        true
    }
}

/// Sanitize an attachment file name: strip any path, cut ADS stream
/// after ':', replace <>"|?*, control and bidi-override chars with '_',
/// remove "..", trim trailing dot/space, prefix reserved device names,
/// cap at 100 chars keeping the extension.
pub fn sanitize_file_name(name: &str) -> String {
    let base = name.rsplit(['/', '\\']).next().unwrap_or(name);
    let base = base.split(':').next().unwrap_or(base);
    let mut cleaned: String = base
        .chars()
        .map(|c| {
            if matches!(c, '<' | '>' | '"' | '|' | '?' | '*')
                || c.is_control()
                || matches!(c,
                    '\u{200e}' | '\u{200f}' | '\u{202a}'..='\u{202e}'
                    | '\u{2066}'..='\u{2069}' | '\u{feff}')
            {
                '_'
            } else {
                c
            }
        })
        .collect();
    while cleaned.contains("..") {
        cleaned = cleaned.replace("..", "_");
    }
    let cleaned = cleaned.trim_end_matches(['.', ' ']).to_string();
    let mut cleaned = if cleaned.is_empty() {
        "_file".to_string()
    } else {
        cleaned
    };
    let stem = cleaned
        .split('.')
        .next()
        .unwrap_or("")
        .to_ascii_uppercase();
    let reserved = matches!(stem.as_str(), "CON" | "PRN" | "AUX" | "NUL")
        || (stem.len() == 4
            && (stem.starts_with("COM") || stem.starts_with("LPT"))
            && stem.as_bytes().get(3).is_some_and(|b| b.is_ascii_digit()));
    if reserved {
        cleaned = format!("_{cleaned}");
    }
    if cleaned.chars().count() > 100 {
        let (stem_part, ext) = match cleaned.rfind('.') {
            Some(i) if i > 0 => (cleaned[..i].to_string(), cleaned[i..].to_string()),
            _ => (cleaned.clone(), String::new()),
        };
        let keep = 100usize.saturating_sub(ext.chars().count());
        let truncated: String = stem_part.chars().take(keep).collect();
        cleaned = format!("{truncated}{ext}");
    }
    cleaned
}

/// Path jail: candidate (relative to workdir, or absolute inside it)
/// must stay inside workdir after lexical normalization. Rejects `..`
/// escapes, sibling-prefix tricks (DanChannelEvil), wildcards, ADS
/// colons in components, and symlink/reparse points in existing parts.
/// Long paths (>260 chars) are preserved verbatim.
pub fn validate_path_jail(workdir: &Path, candidate: &str) -> CoreResult<PathBuf> {
    if candidate.contains('*') || candidate.contains('?') {
        return Err(CoreError::PathJail("wildcards not allowed in path".into()));
    }
    let workdir_abs = normalize_lexical(workdir);
    let cand_path = Path::new(candidate);
    let joined = if cand_path.is_absolute() {
        cand_path.to_path_buf()
    } else {
        workdir_abs.join(cand_path)
    };
    let normalized = normalize_lexical(&joined);
    // Component-wise prefix check defeats sibling-prefix tricks.
    let mut work_components = workdir_abs.components();
    let mut cand_components = normalized.components();
    loop {
        match (work_components.next(), cand_components.next()) {
            (None, _) => break,
            (Some(w), Some(c)) => {
                if !component_eq(&w, &c) {
                    return Err(CoreError::PathJail(format!(
                        "path escapes workdir: {candidate}"
                    )));
                }
            }
            (Some(_), None) => {
                return Err(CoreError::PathJail(format!(
                    "path escapes workdir: {candidate}"
                )))
            }
        }
    }
    for comp in normalized.components() {
        if let Component::Normal(os) = comp {
            let s = os.to_string_lossy();
            if s.contains(':') {
                return Err(CoreError::PathJail(format!(
                    "colon/ADS not allowed in component: {s}"
                )));
            }
        }
    }
    // Symlink / reparse-point awareness on existing ancestors.
    let mut current = PathBuf::new();
    for comp in normalized.components() {
        current.push(comp.as_os_str());
        if let Ok(meta) = std::fs::symlink_metadata(&current) {
            if meta.file_type().is_symlink() {
                return Err(CoreError::PathJail(format!(
                    "symlink/reparse point in path: {}",
                    current.display()
                )));
            }
            #[cfg(windows)]
            {
                use std::os::windows::fs::MetadataExt;
                const FILE_ATTRIBUTE_REPARSE_POINT: u32 = 0x400;
                if meta.file_attributes() & FILE_ATTRIBUTE_REPARSE_POINT != 0 {
                    return Err(CoreError::PathJail(format!(
                        "reparse point in path: {}",
                        current.display()
                    )));
                }
            }
        }
    }
    Ok(normalized)
}

fn component_eq(a: &Component<'_>, b: &Component<'_>) -> bool {
    #[cfg(windows)]
    {
        a.as_os_str()
            .to_string_lossy()
            .eq_ignore_ascii_case(&b.as_os_str().to_string_lossy())
    }
    #[cfg(not(windows))]
    {
        a.as_os_str() == b.as_os_str()
    }
}

/// Lexical normalization: resolve `.` and `..` without touching disk
/// (canonicalize would fail on not-yet-existing destinations and would
/// resolve symlinks we must instead reject).
pub fn normalize_lexical(path: &Path) -> PathBuf {
    let mut out = PathBuf::new();
    for comp in path.components() {
        match comp {
            Component::CurDir => {}
            Component::ParentDir => {
                out.pop();
            }
            other => out.push(other.as_os_str()),
        }
    }
    out
}
