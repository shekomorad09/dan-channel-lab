//! Integration tests: handshake/key exchange, bidirectional mixed
//! Arabic/English text + acks, 50MB streaming transfer, approval
//! reject-default, path jail, clipboard echo suppression, oversized
//! frame, backoff, long paths, proto roundtrips, crypto, allowlist.
use danchannel_core::config::Config;
use danchannel_core::crypto::{
    fingerprint, load_identity, save_identity, verify_paired, verify_signature, Identity,
    SessionKeypair,
};
use danchannel_core::proto::{
    envelope::Payload, Action, ApprovalDecision, ApprovalRequest, ApprovalResponse, Attachment,
    ChatMessage, ClipboardSync, CodeMessage, CommandArgs, CommandMessage, DiscoveryMessage,
    Envelope, ErrorCode, ErrorReport, FileAccept, FileChunk, FileComplete, FileMessage, FileOffer,
    Handshake, HandshakeAck, Heartbeat, MessageAck, MessageStatus, OsType, PairingMessage,
    PingMessage, Pong, ResultMessage, ResultStatus, Sender, TextMessage, TransferResume,
};
use danchannel_core::protocol::{
    action_from_str, action_requires_approval, approval_accepted, command_hash, decode_envelope,
    encode_envelope, frame_bytes, parse_frame_len, sanitize_file_name, validate_path_jail,
    ClipboardGuard,
};
use danchannel_core::transfer::{
    hash_file_streaming, resume_offset, transfer_file, write_chunk_at, ChunkReader,
};
use danchannel_core::transport::{read_envelope, write_envelope, Backoff};
use danchannel_core::{now_unix_ms, CHUNK_SIZE, MAX_FRAME_BYTES, PROTOCOL_VERSION};
use std::io::Write;
use std::path::PathBuf;
use std::time::Duration;

fn envelope(payload: Payload) -> Envelope {
    Envelope {
        protocol_version: PROTOCOL_VERSION,
        message_id: "11111111-2222-3333-4444-555555555555".to_string(),
        numeric_id: 9_999_999_999,
        sender: Sender::Dan as i32,
        author: "shekomorad09".to_string(),
        timestamp_ms: now_unix_ms(),
        payload: Some(payload),
        ..Default::default()
    }
}

fn temp_dir(name: &str) -> PathBuf {
    let dir = std::env::temp_dir().join(format!(
        "danchannel-test-{name}-{}",
        std::process::id()
    ));
    std::fs::create_dir_all(&dir).expect("create temp dir");
    dir
}

#[test]
fn proto_roundtrip_all_message_types() {
    let payloads: Vec<Payload> = vec![
        Payload::Chat(ChatMessage {
            text: "مرحبا hello مختلط".into(),
            reply_to_id: "x".into(),
        }),
        Payload::Command(CommandMessage {
            action: Action::Delete as i32,
            args: Some(CommandArgs {
                path: "old.txt".into(),
                recursive: true,
                ..Default::default()
            }),
            ..Default::default()
        }),
        Payload::Code(CodeMessage {
            language: "PowerShell".into(),
            title: "حذف المؤقتات".into(),
            text: "Remove-Item tmp".into(),
        }),
        Payload::File(FileMessage {
            attachment: Some(Attachment {
                name: "notes.txt".into(),
                size: 5,
                ..Default::default()
            }),
            content: b"hello".to_vec(),
            ..Default::default()
        }),
        Payload::Result(ResultMessage {
            status: ResultStatus::ResultDone as i32,
            action: Action::Ping as i32,
            summary: "pong".into(),
            ..Default::default()
        }),
        Payload::ApprovalRequest(ApprovalRequest {
            nonce: "abc".into(),
            action: Action::Delete as i32,
            author: "shekomorad09".into(),
            command_hash: vec![7u8; 32],
            expires_unix_ms: now_unix_ms() + 120_000,
            ..Default::default()
        }),
        Payload::ApprovalResponse(ApprovalResponse {
            nonce: "abc".into(),
            decision: ApprovalDecision::ApprovalReject as i32,
            command_hash: vec![7u8; 32],
            ..Default::default()
        }),
        Payload::Ping(PingMessage {
            nonce: "n".into(),
            text: "ping".into(),
        }),
        Payload::Discovery(DiscoveryMessage {
            device_name: "toshiba".into(),
            port: 47615,
            ..Default::default()
        }),
        Payload::Pairing(PairingMessage {
            device_name: "phone".into(),
            ..Default::default()
        }),
        Payload::FileChunk(FileChunk {
            transfer_id: "t1".into(),
            offset: 65536,
            chunk_index: 1,
            data: vec![1u8; 100],
            chunk_blake3: vec![2u8; 32],
            whole_blake3: vec![3u8; 32],
            ..Default::default()
        }),
        Payload::TransferResume(TransferResume {
            transfer_id: "t1".into(),
            resume_offset: 65536,
            ..Default::default()
        }),
        Payload::Heartbeat(Heartbeat {
            app: "DanChannelWindow".into(),
            timestamp_unix_ms: now_unix_ms(),
        }),
        Payload::Handshake(Handshake {
            device_id: "a".into(),
            device_name: "Node A".into(),
            os_type: OsType::OsLinux as i32,
            ..Default::default()
        }),
        Payload::HandshakeAck(HandshakeAck {
            device_id: "b".into(),
            os_type: OsType::OsWindows as i32,
            accepted: true,
            ..Default::default()
        }),
        Payload::TextMessage(TextMessage {
            text: "سلام hello".into(),
            formatting: "plain".into(),
            ..Default::default()
        }),
        Payload::MessageAck(MessageAck {
            message_id: "m1".into(),
            status: MessageStatus::MessageRead as i32,
            timestamp_ms: now_unix_ms(),
        }),
        Payload::ClipboardSync(ClipboardSync {
            text: "نسخ copy".into(),
            origin_device_id: "a".into(),
            sequence: 3,
            ..Default::default()
        }),
        Payload::FileOffer(FileOffer {
            transfer_id: "t2".into(),
            file_name: "big.iso".into(),
            total_size: 1_073_741_824,
            chunk_size: 65536,
            ..Default::default()
        }),
        Payload::FileAccept(FileAccept {
            transfer_id: "t2".into(),
            accepted: true,
            resume_offset: 131072,
            ..Default::default()
        }),
        Payload::FileComplete(FileComplete {
            transfer_id: "t2".into(),
            success: true,
            ..Default::default()
        }),
        Payload::Pong(Pong {
            nonce: "n".into(),
            latency_ms: 4,
            timestamp_ms: now_unix_ms(),
        }),
        Payload::ErrorReport(ErrorReport {
            code: ErrorCode::ErrorPermissionRefused as i32,
            message: "refused".into(),
            ..Default::default()
        }),
    ];
    for payload in payloads {
        let env = envelope(payload);
        let bytes = encode_envelope(&env).expect("encode");
        let decoded = decode_envelope(&bytes).expect("decode");
        assert_eq!(env, decoded);
    }
}

#[test]
fn approval_reject_default() {
    let args = CommandArgs {
        path: "old.txt".into(),
        ..Default::default()
    };
    let hash = command_hash(Action::Delete, &args).to_vec();
    let request = ApprovalRequest {
        nonce: "nonce-1".into(),
        action: Action::Delete as i32,
        command_hash: hash.clone(),
        expires_unix_ms: now_unix_ms() + 120_000,
        ..Default::default()
    };
    let now = now_unix_ms();
    // Default/unknown decision = reject.
    let resp = ApprovalResponse {
        nonce: "nonce-1".into(),
        decision: ApprovalDecision::ApprovalUnknown as i32,
        command_hash: hash.clone(),
        ..Default::default()
    };
    assert!(!approval_accepted(&request, &resp, now));
    // Explicit reject.
    let resp = ApprovalResponse {
        decision: ApprovalDecision::ApprovalReject as i32,
        ..resp.clone()
    };
    assert!(!approval_accepted(&request, &resp, now));
    // Approve with wrong nonce / wrong hash / expired = reject.
    let bad_nonce = ApprovalResponse {
        nonce: "NONCE-1".into(),
        decision: ApprovalDecision::ApprovalApprove as i32,
        command_hash: hash.clone(),
        ..Default::default()
    };
    assert!(!approval_accepted(&request, &bad_nonce, now));
    let bad_hash = ApprovalResponse {
        nonce: "nonce-1".into(),
        decision: ApprovalDecision::ApprovalApprove as i32,
        command_hash: vec![0u8; 32],
        ..Default::default()
    };
    assert!(!approval_accepted(&request, &bad_hash, now));
    let good = ApprovalResponse {
        nonce: "nonce-1".into(),
        decision: ApprovalDecision::ApprovalApprove as i32,
        command_hash: hash,
        ..Default::default()
    };
    assert!(approval_accepted(&request, &good, now));
    assert!(!approval_accepted(
        &request,
        &good,
        request.expires_unix_ms + 1
    ));
    // Sensitive vs safe actions.
    for name in ["read-text", "copy", "move", "delete", "zip", "file"] {
        let a = action_from_str(name).expect("known action");
        assert!(action_requires_approval(a), "{name} must need approval");
    }
    for name in ["ping", "list", "tree", "find", "hash", "diskfree"] {
        let a = action_from_str(name).expect("known action");
        assert!(!action_requires_approval(a), "{name} must not need approval");
    }
    assert!(action_from_str("shell").is_none());
}

#[test]
fn path_jail_escapes_rejected() {
    let dir = temp_dir("jail");
    let workdir = dir.join("DanChannel");
    std::fs::create_dir_all(&workdir).expect("workdir");
    assert!(validate_path_jail(&workdir, "notes.txt").is_ok());
    assert!(validate_path_jail(&workdir, "sub/ملف عربي.txt").is_ok());
    assert!(validate_path_jail(&workdir, "../escape.txt").is_err());
    assert!(validate_path_jail(&workdir, "sub/../../escape.txt").is_err());
    let sibling = dir.join("DanChannelEvil").join("x.txt");
    assert!(validate_path_jail(&workdir, &sibling.to_string_lossy()).is_err());
    assert!(validate_path_jail(&workdir, "*.txt").is_err());
    assert!(validate_path_jail(&workdir, "file.txt:ads").is_err());
    #[cfg(unix)]
    {
        let outside = dir.join("outside.txt");
        std::fs::write(&outside, b"x").expect("outside");
        let link = workdir.join("link.txt");
        let _ = std::fs::remove_file(&link);
        std::os::unix::fs::symlink(&outside, &link).expect("symlink");
        assert!(validate_path_jail(&workdir, "link.txt").is_err());
    }
    let _ = std::fs::remove_dir_all(&dir);
}

#[test]
fn long_path_and_mixed_text_preserved() {
    let long_component = "مجلد-طويل-".repeat(30);
    let long_path = format!("D:\\DanChannel\\{long_component}\\ملف نهائي final.txt");
    assert!(long_path.chars().count() > 260);
    let env = envelope(Payload::FileOffer(FileOffer {
        transfer_id: "long".into(),
        file_name: "ملف نهائي final.txt".into(),
        source_path: long_path.clone(),
        total_size: 123,
        chunk_size: 65536,
        ..Default::default()
    }));
    let decoded = decode_envelope(&encode_envelope(&env).expect("encode")).expect("decode");
    match decoded.payload {
        Some(Payload::FileOffer(offer)) => assert_eq!(offer.source_path, long_path),
        other => panic!("unexpected payload: {other:?}"),
    }
    // Sanitizer: bidi trick, ADS, reserved name, path stripping.
    assert_eq!(sanitize_file_name("report\u{202e}gnp.exe"), "report_gnp.exe");
    assert_eq!(sanitize_file_name(r"C:\evil\notes.txt:ads"), "notes.txt");
    assert_eq!(sanitize_file_name("CON.txt"), "_CON.txt");
}

#[test]
fn clipboard_echo_suppression() {
    let mut guard = ClipboardGuard::new("device-a");
    let own_seq = guard.next_outgoing();
    // Our own sync echoed back is dropped.
    assert!(!guard.should_apply(&ClipboardSync {
        text: "x".into(),
        origin_device_id: "device-a".into(),
        sequence: own_seq,
        ..Default::default()
    }));
    // Fresh peer sync applies once; replay/older sequence dropped.
    let peer = ClipboardSync {
        text: "مرحبا".into(),
        origin_device_id: "device-b".into(),
        sequence: 5,
        ..Default::default()
    };
    assert!(guard.should_apply(&peer));
    assert!(!guard.should_apply(&peer));
    let older = ClipboardSync {
        sequence: 4,
        ..peer.clone()
    };
    assert!(!guard.should_apply(&older));
    let newer = ClipboardSync {
        sequence: 6,
        ..peer
    };
    assert!(guard.should_apply(&newer));
}

#[test]
fn oversized_frame_rejected() {
    let header = ((MAX_FRAME_BYTES as u32) + 1).to_be_bytes();
    assert!(parse_frame_len(header).is_err());
    assert_eq!(
        parse_frame_len((MAX_FRAME_BYTES as u32).to_be_bytes()).expect("max ok"),
        MAX_FRAME_BYTES
    );
    assert!(frame_bytes(&vec![0u8; MAX_FRAME_BYTES + 1]).is_err());
    assert!(decode_envelope(&vec![0u8; MAX_FRAME_BYTES + 1]).is_err());
}

#[test]
fn backoff_sequence() {
    let mut backoff = Backoff::new(Duration::from_millis(250), Duration::from_secs(2));
    let seq: Vec<u64> = (0..6).map(|_| backoff.next_delay().as_millis() as u64).collect();
    assert_eq!(seq, vec![250, 500, 1000, 2000, 2000, 2000]);
    backoff.reset();
    assert_eq!(backoff.next_delay(), Duration::from_millis(250));
}

#[test]
fn crypto_sign_verify_and_x25519() {
    let identity = Identity::generate().expect("identity");
    let message = "أمر delete old.txt".as_bytes();
    let signature = identity.sign(message);
    verify_signature(&identity.public_key_bytes(), message, &signature).expect("verify");
    assert!(verify_signature(&identity.public_key_bytes(), b"tampered", &signature).is_err());
    let a = SessionKeypair::generate().expect("a");
    let b = SessionKeypair::generate().expect("b");
    let key_a = a.agree(&b.public_key_bytes()).expect("agree a");
    let key_b = b.agree(&a.public_key_bytes()).expect("agree b");
    assert_eq!(key_a, key_b);
    assert!(a.agree(&[0u8; 32]).is_err());
    // Paired fingerprint allowlist: empty refuses, listed accepts.
    let fp = fingerprint(&identity.public_key_bytes());
    assert!(verify_paired(&identity.public_key_bytes(), &[]).is_err());
    assert_eq!(
        verify_paired(&identity.public_key_bytes(), std::slice::from_ref(&fp)).expect("paired"),
        fp
    );
    // Save/load roundtrip.
    let dir = temp_dir("identity");
    let path = dir.join("identity.txt");
    save_identity(&path, &identity).expect("save");
    let loaded = load_identity(&path).expect("load");
    assert_eq!(loaded.public_key_bytes(), identity.public_key_bytes());
    assert!(save_identity(&path, &identity).is_err()); // never overwrite
    let _ = std::fs::remove_dir_all(&dir);
}

#[test]
fn author_allowlist_and_config() {
    let workdir = temp_dir("config");
    let text = format!(
        "workdir = {}\nowner = shekomorad09\ndevice_name = toshiba\nport = 47615\npaired_fingerprints = ABC123, def456\n",
        workdir.display()
    );
    let cfg = Config::parse(&text).expect("config");
    assert!(cfg.author_allowed("ShekoMorad09"));
    assert!(!cfg.author_allowed("intruder"));
    assert!(cfg.fingerprint_paired("abc123"));
    assert!(!cfg.fingerprint_paired("ffffff"));
    assert!(Config::parse("owner = x\nbogus_key = 1\n").is_err());
    let _ = std::fs::remove_dir_all(&workdir);
}

#[test]
fn streaming_hash_and_chunk_resume() {
    let dir = temp_dir("chunks");
    let src = dir.join("src.bin");
    // 16 MiB deterministic pattern, written chunked.
    {
        let mut file = std::fs::File::create(&src).expect("create");
        let chunk = vec![0xABu8; CHUNK_SIZE];
        for _ in 0..256 {
            file.write_all(&chunk).expect("write");
        }
    }
    let digest = hash_file_streaming(&src).expect("hash");
    assert_eq!(digest.size, 16 * 1024 * 1024);
    assert_eq!(digest.chunk_count, 256);
    // Chunked copy with a simulated interruption + resume offset.
    let dst = dir.join("dst.bin");
    let mut reader = ChunkReader::open(&src, 0).expect("reader");
    let mut written = 0u64;
    for _ in 0..10 {
        let chunk = reader.next_chunk().expect("chunk").expect("some");
        write_chunk_at(&dst, chunk.offset, &chunk.data, &chunk.chunk_blake3).expect("write");
        written += chunk.data.len() as u64;
    }
    assert_eq!(resume_offset(&dst), written);
    let mut reader = ChunkReader::open(&src, written).expect("resume reader");
    while let Some(chunk) = reader.next_chunk().expect("chunk") {
        write_chunk_at(&dst, chunk.offset, &chunk.data, &chunk.chunk_blake3).expect("write");
    }
    assert_eq!(hash_file_streaming(&dst).expect("dst hash").blake3, digest.blake3);
    // Bad chunk hash is refused.
    assert!(write_chunk_at(&dst, 0, b"data", &[0u8; 32]).is_err());
    let _ = std::fs::remove_dir_all(&dir);
}

#[test]
fn handshake_text_ack_over_duplex_transport() {
    let runtime = tokio::runtime::Builder::new_current_thread()
        .enable_io()
        .enable_time()
        .build()
        .expect("runtime");
    runtime.block_on(async {
        let (mut a_side, mut b_side) = tokio::io::duplex(256 * 1024);
        let identity_a = Identity::generate().expect("id a");
        let identity_b = Identity::generate().expect("id b");
        let session_a = SessionKeypair::generate().expect("sess a");
        let session_b = SessionKeypair::generate().expect("sess b");

        // Node A -> Handshake, Node B verifies identity + fingerprint.
        let handshake = envelope(Payload::Handshake(Handshake {
            device_id: "a".into(),
            device_name: "Node A لينكس".into(),
            os_type: OsType::OsLinux as i32,
            public_key: identity_a.public_key_bytes().to_vec(),
            x25519_public_key: session_a.public_key_bytes().to_vec(),
            auth_fingerprint: fingerprint(&identity_a.public_key_bytes()),
            protocol_version: PROTOCOL_VERSION,
        }));
        write_envelope(&mut a_side, &handshake).await.expect("write hs");
        let received = read_envelope(&mut b_side).await.expect("read hs");
        let (peer_pk, peer_x) = match received.payload {
            Some(Payload::Handshake(hs)) => {
                assert_eq!(hs.auth_fingerprint, fingerprint(&hs.public_key));
                verify_paired(&hs.public_key, std::slice::from_ref(&hs.auth_fingerprint))
                    .expect("paired");
                (hs.public_key, hs.x25519_public_key)
            }
            other => panic!("unexpected: {other:?}"),
        };
        // Signed proof from A verifies under the handshake identity.
        let proof = identity_a.sign(b"handshake-proof");
        verify_signature(&peer_pk, b"handshake-proof", &proof).expect("proof");
        let key_b = session_b.agree(&peer_x).expect("agree b");

        // Node B -> HandshakeAck; A derives the same session key.
        let ack = envelope(Payload::HandshakeAck(HandshakeAck {
            device_id: "b".into(),
            device_name: "Node B ويندوز".into(),
            os_type: OsType::OsWindows as i32,
            public_key: identity_b.public_key_bytes().to_vec(),
            x25519_public_key: session_b.public_key_bytes().to_vec(),
            auth_fingerprint: fingerprint(&identity_b.public_key_bytes()),
            accepted: true,
            ..Default::default()
        }));
        write_envelope(&mut b_side, &ack).await.expect("write ack");
        let received = read_envelope(&mut a_side).await.expect("read ack");
        let key_a = match received.payload {
            Some(Payload::HandshakeAck(ack)) => {
                assert!(ack.accepted);
                session_a.agree(&ack.x25519_public_key).expect("agree a")
            }
            other => panic!("unexpected: {other:?}"),
        };
        assert_eq!(key_a, key_b);

        // Bidirectional mixed Arabic/English text + delivered/read acks.
        let text = envelope(Payload::TextMessage(TextMessage {
            text: "مرحبا Sherif، الملف جاهز hello".into(),
            formatting: "plain".into(),
            ..Default::default()
        }));
        let text_id = text.message_id.clone();
        write_envelope(&mut a_side, &text).await.expect("write text");
        let received = read_envelope(&mut b_side).await.expect("read text");
        match received.payload {
            Some(Payload::TextMessage(t)) => {
                assert_eq!(t.text, "مرحبا Sherif، الملف جاهز hello")
            }
            other => panic!("unexpected: {other:?}"),
        }
        for status in [MessageStatus::MessageDelivered, MessageStatus::MessageRead] {
            let ack = envelope(Payload::MessageAck(MessageAck {
                message_id: text_id.clone(),
                status: status as i32,
                timestamp_ms: now_unix_ms(),
            }));
            write_envelope(&mut b_side, &ack).await.expect("write ack");
            let received = read_envelope(&mut a_side).await.expect("read ack");
            match received.payload {
                Some(Payload::MessageAck(a)) => {
                    assert_eq!(a.message_id, text_id);
                    assert_eq!(a.status, status as i32);
                }
                other => panic!("unexpected: {other:?}"),
            }
        }
        // Reply B -> A.
        let reply = envelope(Payload::TextMessage(TextMessage {
            text: "تمام، استلمت received".into(),
            ..Default::default()
        }));
        write_envelope(&mut b_side, &reply).await.expect("write reply");
        let received = read_envelope(&mut a_side).await.expect("read reply");
        assert!(matches!(received.payload, Some(Payload::TextMessage(_))));
    });
}

#[test]
fn transfer_50mb_streamed_blake3_match() {
    let dir = temp_dir("50mb");
    let src = dir.join("src50.bin");
    let dst = dir.join("dst50.bin");
    // 50 MiB pattern written chunked (never whole file in RAM).
    {
        let mut file = std::fs::File::create(&src).expect("create");
        let mut chunk = vec![0u8; CHUNK_SIZE];
        for i in 0..800u32 {
            for (j, byte) in chunk.iter_mut().enumerate() {
                *byte = ((i as usize + j) % 251) as u8;
            }
            file.write_all(&chunk).expect("write chunk");
        }
    }
    let runtime = tokio::runtime::Builder::new_current_thread()
        .enable_io()
        .enable_time()
        .build()
        .expect("runtime");
    let report = runtime
        .block_on(transfer_file(&src, &dst, 0))
        .expect("transfer");
    assert_eq!(report.total_size, 800 * CHUNK_SIZE as u64);
    assert_eq!(report.bytes_written, report.total_size);
    let src_hash = hash_file_streaming(&src).expect("src hash");
    let dst_hash = hash_file_streaming(&dst).expect("dst hash");
    assert_eq!(src_hash.blake3, dst_hash.blake3);
    assert_eq!(report.blake3_hex, src_hash.blake3_hex);
    let _ = std::fs::remove_dir_all(&dir);
}

#[test]
fn canonical_args_no_boundary_collision() {
    use danchannel_core::protocol::{command_hash, file_receive_hash};
    // Reviewer collision pair: value containing a forged field boundary.
    let a = CommandArgs {
        path: "x\nsource=evil".into(),
        source: String::new(),
        ..Default::default()
    };
    let b = CommandArgs {
        path: "x".into(),
        source: "evil".into(),
        ..Default::default()
    };
    assert_ne!(
        command_hash(Action::Copy, &a),
        command_hash(Action::Copy, &b)
    );
    let c = CommandArgs {
        path: "a;source=b".into(),
        ..Default::default()
    };
    let d = CommandArgs {
        path: "a".into(),
        source: "b".into(),
        ..Default::default()
    };
    assert_ne!(
        command_hash(Action::Copy, &c),
        command_hash(Action::Copy, &d)
    );
    // File-receive hash binds content + name + size.
    let h1 = file_receive_hash(&[1u8; 32], "notes.txt", 5);
    assert_ne!(h1, file_receive_hash(&[2u8; 32], "notes.txt", 5));
    assert_ne!(h1, file_receive_hash(&[1u8; 32], "other.txt", 5));
    assert_ne!(h1, file_receive_hash(&[1u8; 32], "notes.txt", 6));
}

#[test]
fn validate_file_envelope_strict() {
    // Empty content with declared size > 0: reject.
    let env = envelope(Payload::File(FileMessage {
        attachment: Some(Attachment {
            name: "x.txt".into(),
            size: 10,
            ..Default::default()
        }),
        content: Vec::new(),
        ..Default::default()
    }));
    assert!(encode_envelope(&env).is_err());
    // Content present but size absent (0): reject mismatch.
    let env = envelope(Payload::File(FileMessage {
        attachment: Some(Attachment {
            name: "x.txt".into(),
            size: 0,
            ..Default::default()
        }),
        content: b"hello".to_vec(),
        ..Default::default()
    }));
    assert!(encode_envelope(&env).is_err());
    // Legacy base64: valid, size matches.
    let env = envelope(Payload::File(FileMessage {
        attachment: Some(Attachment {
            name: "x.txt".into(),
            size: 5,
            ..Default::default()
        }),
        content_base64_legacy: "aGVsbG8=".into(),
        ..Default::default()
    }));
    assert!(encode_envelope(&env).is_ok());
    // Legacy base64 over cap / invalid / size mismatch: reject.
    for (b64, size) in [("aGVsbG8=", 4u64), ("not!base64", 5), ("aGVsbG8", 5)] {
        let env = envelope(Payload::File(FileMessage {
            attachment: Some(Attachment {
                name: "x.txt".into(),
                size,
                ..Default::default()
            }),
            content_base64_legacy: b64.into(),
            ..Default::default()
        }));
        assert!(encode_envelope(&env).is_err(), "b64 {b64} size {size}");
    }
    // Command limits: depth > 8, max_results > 500, read-text ext.
    for args in [
        CommandArgs { depth: 9, ..Default::default() },
        CommandArgs { max_results: 501, ..Default::default() },
    ] {
        let env = envelope(Payload::Command(CommandMessage {
            action: Action::Tree as i32,
            args: Some(args),
            ..Default::default()
        }));
        assert!(encode_envelope(&env).is_err());
    }
    let env = envelope(Payload::Command(CommandMessage {
        action: Action::ReadText as i32,
        args: Some(CommandArgs {
            path: "evil.exe".into(),
            ..Default::default()
        }),
        ..Default::default()
    }));
    assert!(encode_envelope(&env).is_err());
}

#[test]
fn corrupted_destination_prefix_refuses_resume() {
    use danchannel_core::transfer::transfer_file_verified;
    let dir = temp_dir("corrupt-prefix");
    let src = dir.join("src.bin");
    let dst = dir.join("dst.bin");
    std::fs::write(&src, vec![7u8; 200_000]).expect("src");
    // Destination prefix is corrupted/foreign data.
    std::fs::write(&dst, vec![9u8; 65_536]).expect("dst");
    let runtime = tokio::runtime::Builder::new_current_thread()
        .enable_io()
        .enable_time()
        .build()
        .expect("runtime");
    let result = runtime.block_on(transfer_file_verified(&src, &dst, 65_536, None));
    assert!(result.is_err());
    // Correct prefix resumes and whole-file expected hash verifies.
    std::fs::write(&dst, vec![7u8; 65_536]).expect("dst fix");
    let expected = hash_file_streaming(&src).expect("hash");
    let report = runtime
        .block_on(transfer_file_verified(
            &src,
            &dst,
            65_536,
            Some(&expected.blake3),
        ))
        .expect("resume ok");
    assert_eq!(report.blake3_hex, expected.blake3_hex);
    // Wrong expected whole hash fails.
    let dst2 = dir.join("dst2.bin");
    let result = runtime.block_on(transfer_file_verified(
        &src,
        &dst2,
        0,
        Some(&[0u8; 32]),
    ));
    assert!(result.is_err());
    // Inbox no-overwrite.
    use danchannel_core::transfer::write_new_no_overwrite;
    let inbox_file = dir.join("inbox.txt");
    write_new_no_overwrite(&inbox_file, b"one").expect("first");
    assert!(write_new_no_overwrite(&inbox_file, b"two").is_err());
    let _ = std::fs::remove_dir_all(&dir);
}

#[test]
fn approval_summary_truncation_and_heartbeat() {
    use danchannel_core::protocol::{heartbeat_fresh, truncate_approval_summary};
    let long = "أ".repeat(5000);
    let (display, truncated) = truncate_approval_summary(&long);
    assert!(truncated);
    assert!(display.contains("TRUNCATED"));
    let (display, truncated) = truncate_approval_summary("short");
    assert!(!truncated);
    assert_eq!(display, "short");
    assert!(heartbeat_fresh(1_000, 20_000));
    assert!(!heartbeat_fresh(1_000, 31_000));
    assert!(!heartbeat_fresh(50_000, 1_000));
}
