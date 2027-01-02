//! danchannel-core CLI / daemon.
//! Subcommands: help, version, identity [--save <path>],
//! hash-file <path>, transfer-demo <src> <dst>, serve [addr],
//! daemon [addr], idle (RAM measurement: prints RSS then sleeps).
use danchannel_core::crypto::{save_identity, Identity};
use danchannel_core::crypto::fingerprint;
use danchannel_core::proto::{
    envelope::Payload, Action, Envelope, ErrorCode, ErrorReport, HandshakeAck, OsType,
    PingMessage, Pong, ResultMessage, ResultStatus, Sender,
};
use danchannel_core::protocol::{action_requires_approval, new_nonce};
use danchannel_core::transfer::{hash_file_streaming, transfer_file};
use danchannel_core::transport::{read_envelope, write_envelope};
use danchannel_core::{now_unix_ms, CoreResult, PROTOCOL_VERSION};
use std::path::Path;
use std::process::ExitCode;

fn print_help() {
    println!("danchannel-core {}", env!("CARGO_PKG_VERSION"));
    println!("usage:");
    println!("  danchannel-core help | version");
    println!("  danchannel-core identity [--save <path>]");
    println!("  danchannel-core hash-file <path>          streaming BLAKE3");
    println!("  danchannel-core transfer-demo <src> <dst> 64KiB streaming copy + peak RSS");
    println!("  danchannel-core serve [addr]              loopback framed server");
    println!("  danchannel-core daemon [addr]             serve until Ctrl+C/SIGTERM");
    println!("  danchannel-core idle                      print RSS, sleep (RAM measure)");
}

/// Peak RSS of this process in KiB, self-reported for CI measurement.
/// Linux: VmHWM from /proc/self/status. Windows: PeakWorkingSetSize.
fn peak_rss_kib() -> u64 {
    #[cfg(target_os = "linux")]
    {
        if let Ok(status) = std::fs::read_to_string("/proc/self/status") {
            for line in status.lines() {
                if let Some(rest) = line.strip_prefix("VmHWM:") {
                    let num: String = rest.chars().filter(|c| c.is_ascii_digit()).collect();
                    if let Ok(v) = num.parse::<u64>() {
                        return v;
                    }
                }
            }
        }
        0
    }
    #[cfg(windows)]
    {
        #[repr(C)]
        struct ProcessMemoryCounters {
            cb: u32,
            page_fault_count: u32,
            peak_working_set_size: usize,
            working_set_size: usize,
            quota_peak_paged_pool_usage: usize,
            quota_paged_pool_usage: usize,
            quota_peak_non_paged_pool_usage: usize,
            quota_non_paged_pool_usage: usize,
            pagefile_usage: usize,
            peak_pagefile_usage: usize,
        }
        #[link(name = "kernel32")]
        extern "system" {
            fn GetCurrentProcess() -> *mut core::ffi::c_void;
            fn K32GetProcessMemoryInfo(
                process: *mut core::ffi::c_void,
                counters: *mut ProcessMemoryCounters,
                cb: u32,
            ) -> i32;
        }
        let mut counters = ProcessMemoryCounters {
            cb: std::mem::size_of::<ProcessMemoryCounters>() as u32,
            page_fault_count: 0,
            peak_working_set_size: 0,
            working_set_size: 0,
            quota_peak_paged_pool_usage: 0,
            quota_paged_pool_usage: 0,
            quota_peak_non_paged_pool_usage: 0,
            quota_non_paged_pool_usage: 0,
            pagefile_usage: 0,
            peak_pagefile_usage: 0,
        };
        // SAFETY: counters is a valid, correctly-sized out parameter.
        let ok = unsafe {
            K32GetProcessMemoryInfo(
                GetCurrentProcess(),
                &mut counters,
                std::mem::size_of::<ProcessMemoryCounters>() as u32,
            )
        };
        if ok != 0 {
            (counters.peak_working_set_size / 1024) as u64
        } else {
            0
        }
    }
    #[cfg(not(any(target_os = "linux", windows)))]
    {
        0
    }
}

fn result_envelope(status: ResultStatus, action: Action, summary: &str) -> Envelope {
    Envelope {
        protocol_version: PROTOCOL_VERSION,
        message_id: new_nonce().unwrap_or_default(),
        timestamp_ms: now_unix_ms(),
        sender: Sender::Core as i32,
        payload: Some(Payload::Result(ResultMessage {
            status: status as i32,
            action: action as i32,
            summary: summary.to_string(),
            ..Default::default()
        })),
        ..Default::default()
    }
}

/// Daemon policy: author allowlist + paired fingerprints.
/// Empty lists = not configured (demo); non-empty = enforced.
#[derive(Clone, Default)]
struct Policy {
    authors: Vec<String>,
    paired_fingerprints: Vec<String>,
}

fn error_envelope(code: ErrorCode, message: &str, reply_to: &str) -> Envelope {
    Envelope {
        protocol_version: PROTOCOL_VERSION,
        message_id: new_nonce().unwrap_or_default(),
        timestamp_ms: now_unix_ms(),
        sender: Sender::Core as i32,
        payload: Some(Payload::ErrorReport(ErrorReport {
            code: code as i32,
            message: message.to_string(),
            in_reply_to_id: reply_to.to_string(),
        })),
        ..Default::default()
    }
}

/// Handler: author allowlist on every type, paired-fingerprint check
/// on handshake, Ping -> Pong, sensitive command -> REJECTED
/// (approval reject-default), unknown -> ErrorReport unsupported.
fn handle(env: Envelope, policy: &Policy) -> Envelope {
    if !policy.authors.is_empty()
        && !env.author.is_empty()
        && !policy
            .authors
            .iter()
            .any(|a| a.eq_ignore_ascii_case(&env.author))
    {
        return error_envelope(
            ErrorCode::ErrorAuthorNotAllowed,
            "author not in allowlist",
            &env.message_id,
        );
    }
    match env.payload {
        Some(Payload::Handshake(hs)) => {
            let actual = fingerprint(&hs.public_key);
            let paired_ok = policy.paired_fingerprints.is_empty()
                || policy
                    .paired_fingerprints
                    .iter()
                    .any(|f| f.eq_ignore_ascii_case(&actual));
            let accepted = actual == hs.auth_fingerprint && paired_ok;
            Envelope {
                protocol_version: PROTOCOL_VERSION,
                message_id: new_nonce().unwrap_or_default(),
                timestamp_ms: now_unix_ms(),
                sender: Sender::Core as i32,
                payload: Some(Payload::HandshakeAck(HandshakeAck {
                    device_id: "danchannel-core".into(),
                    device_name: "danchannel-core".into(),
                    os_type: if cfg!(windows) {
                        OsType::OsWindows as i32
                    } else {
                        OsType::OsLinux as i32
                    },
                    auth_fingerprint: actual,
                    accepted,
                    refusal_reason: if accepted {
                        String::new()
                    } else {
                        "fingerprint mismatch or device not paired".into()
                    },
                    ..Default::default()
                })),
                ..Default::default()
            }
        }
        Some(Payload::Ping(ping)) => Envelope {
            protocol_version: PROTOCOL_VERSION,
            message_id: new_nonce().unwrap_or_default(),
            timestamp_ms: now_unix_ms(),
            sender: Sender::Core as i32,
            payload: Some(Payload::Pong(Pong {
                nonce: ping.nonce,
                latency_ms: 0,
                timestamp_ms: now_unix_ms(),
            })),
            ..Default::default()
        },
        Some(Payload::Command(cmd)) => {
            let action = Action::try_from(cmd.action).unwrap_or(Action::Unknown);
            if action_requires_approval(action) {
                result_envelope(
                    ResultStatus::ResultRejected,
                    action,
                    "rejected: approval required, default is reject",
                )
            } else if action == Action::Ping {
                result_envelope(ResultStatus::ResultDone, action, "pong - القناة تعمل")
            } else {
                error_envelope(
                    ErrorCode::ErrorUnsupported,
                    "action not implemented in phase-1 daemon",
                    &env.message_id,
                )
            }
        }
        Some(Payload::Chat(chat)) => {
            result_envelope(ResultStatus::ResultDone, Action::Chat, &chat.text)
        }
        Some(Payload::TextMessage(text)) => {
            result_envelope(ResultStatus::ResultDone, Action::Chat, &text.text)
        }
        _ => error_envelope(
            ErrorCode::ErrorUnsupported,
            "unsupported payload in phase-1 daemon",
            &env.message_id,
        ),
    }
}

const MAX_CONNECTIONS: usize = 16;

async fn serve(addr: &str, policy: Policy) -> CoreResult<()> {
    use std::sync::atomic::{AtomicUsize, Ordering};
    use std::sync::Arc;
    let listener = tokio::net::TcpListener::bind(addr).await?;
    println!("listening on {addr}");
    tracing::info!(%addr, "danchannel-core serving");
    let active = Arc::new(AtomicUsize::new(0));
    loop {
        tokio::select! {
            accepted = listener.accept() => {
                let (mut stream, peer) = accepted?;
                if active.load(Ordering::SeqCst) >= MAX_CONNECTIONS {
                    tracing::warn!(%peer, "connection cap reached, refusing");
                    continue;
                }
                tracing::info!(%peer, "connection");
                let policy = policy.clone();
                let active = Arc::clone(&active);
                active.fetch_add(1, Ordering::SeqCst);
                tokio::spawn(async move {
                    while let Ok(env) = read_envelope(&mut stream).await {
                        let response = handle(env, &policy);
                        if write_envelope(&mut stream, &response).await.is_err() {
                            break;
                        }
                    }
                    active.fetch_sub(1, Ordering::SeqCst);
                });
            }
            _ = shutdown_signal() => {
                println!("shutdown signal received, draining connections");
                // Graceful drain: wait up to 5s for active tasks.
                for _ in 0..50 {
                    if active.load(Ordering::SeqCst) == 0 {
                        break;
                    }
                    tokio::time::sleep(std::time::Duration::from_millis(100)).await;
                }
                println!("shutdown complete");
                return Ok(());
            }
        }
    }
}

async fn shutdown_signal() {
    #[cfg(unix)]
    {
        use tokio::signal::unix::{signal, SignalKind};
        let mut sigterm = match signal(SignalKind::terminate()) {
            Ok(s) => s,
            Err(_) => {
                let _ = tokio::signal::ctrl_c().await;
                return;
            }
        };
        tokio::select! {
            _ = tokio::signal::ctrl_c() => {}
            _ = sigterm.recv() => {}
        }
    }
    #[cfg(not(unix))]
    {
        let _ = tokio::signal::ctrl_c().await;
    }
}

fn run() -> anyhow::Result<()> {
    tracing_subscriber::fmt()
        .with_max_level(tracing::Level::INFO)
        .with_target(false)
        .init();
    let args: Vec<String> = std::env::args().skip(1).collect();
    let cmd = args.first().map(|s| s.as_str()).unwrap_or("help");
    match cmd {
        "help" | "--help" | "-h" => print_help(),
        "version" | "--version" => {
            println!("danchannel-core {}", env!("CARGO_PKG_VERSION"));
        }
        "identity" => {
            let identity = Identity::generate()?;
            println!("public_key_hex={}", identity.public_key_hex());
            println!(
                "fingerprint={}",
                fingerprint(&identity.public_key_bytes())
            );
            if args.get(1).map(|s| s.as_str()) == Some("--save") {
                let path = args.get(2).ok_or_else(|| {
                    danchannel_core::CoreError::Config("identity --save needs a path".into())
                })?;
                save_identity(Path::new(path), &identity)?;
                println!("saved={path}");
            }
        }
        "hash-file" => {
            let path = args.get(1).ok_or_else(|| {
                danchannel_core::CoreError::Config("hash-file needs a path".into())
            })?;
            let digest = hash_file_streaming(Path::new(path))?;
            println!("size={}", digest.size);
            println!("chunks={}", digest.chunk_count);
            println!("blake3={}", digest.blake3_hex);
        }
        "transfer-demo" => {
            let src = args.get(1).ok_or_else(|| {
                danchannel_core::CoreError::Config("transfer-demo needs <src> <dst>".into())
            })?;
            let dst = args.get(2).ok_or_else(|| {
                danchannel_core::CoreError::Config("transfer-demo needs <src> <dst>".into())
            })?;
            let runtime = tokio::runtime::Builder::new_current_thread()
                .enable_io()
                .enable_time()
                .build()?;
            let report = runtime.block_on(transfer_file(Path::new(src), Path::new(dst), 0))?;
            println!("total_size={}", report.total_size);
            println!("bytes_written={}", report.bytes_written);
            println!("chunks={}", report.chunk_count);
            println!("blake3={}", report.blake3_hex);
            println!("peak_rss_kib={}", peak_rss_kib());
        }
        "serve" | "daemon" => {
            let mut addr = "127.0.0.1:47615".to_string();
            let mut policy = Policy::default();
            let mut mdns = false;
            let mut i = 1;
            while i < args.len() {
                match args[i].as_str() {
                    "--owner" => {
                        if let Some(v) = args.get(i + 1) {
                            policy.authors =
                                v.split(',').map(|s| s.trim().to_string()).collect();
                            i += 1;
                        }
                    }
                    "--paired" => {
                        if let Some(v) = args.get(i + 1) {
                            policy.paired_fingerprints =
                                v.split(',').map(|s| s.trim().to_string()).collect();
                            i += 1;
                        }
                    }
                    "--mdns" => mdns = true,
                    other => addr = other.to_string(),
                }
                i += 1;
            }
            if mdns {
                // Optional mDNS registration (best effort, logged).
                match danchannel_core::discovery::MdnsDiscovery::new() {
                    Ok(d) => {
                        let port = addr
                            .rsplit(':')
                            .next()
                            .and_then(|s| s.parse::<u16>().ok())
                            .unwrap_or(47615);
                        match d.register(
                            "danchannel-core",
                            "danchannel-core.local.",
                            "127.0.0.1",
                            port,
                            danchannel_core::discovery::local_os_name(),
                            "",
                        ) {
                            Ok(()) => println!("mdns registered _danchannel._udp.local."),
                            Err(e) => eprintln!("mdns register failed: {e}"),
                        }
                        std::mem::forget(d);
                    }
                    Err(e) => eprintln!("mdns unavailable: {e}"),
                }
            }
            let runtime = tokio::runtime::Builder::new_current_thread()
                .enable_io()
                .enable_time()
                .build()?;
            runtime.block_on(serve(&addr, policy))?;
        }
        "idle" => {
            // Touch minimal state, report RSS, then sleep for external
            // measurement (CI samples WorkingSet/RSS while we sleep).
            let _ping = PingMessage::default();
            println!("idle_ready peak_rss_kib={}", peak_rss_kib());
            use std::io::Write;
            let _ = std::io::stdout().flush();
            loop {
                std::thread::sleep(std::time::Duration::from_secs(3600));
            }
        }
        other => {
            eprintln!("unknown subcommand: {other}");
            print_help();
            return Err(danchannel_core::CoreError::Config(format!(
                "unknown subcommand: {other}"
            ))
            .into());
        }
    }
    Ok(())
}

fn main() -> ExitCode {
    match run() {
        Ok(()) => ExitCode::SUCCESS,
        Err(e) => {
            eprintln!("error: {e}");
            ExitCode::FAILURE
        }
    }
}
