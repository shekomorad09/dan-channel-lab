//! Transport: bidirectional length-prefixed framed streams
//! (4-byte BE length, Max Frame 2 MiB) over TCP, with TLS 1.3 via
//! rustls (tokio-rustls) config builders, plus exponential-backoff
//! reconnect. Choice: tokio-rustls+rustls over quinn/QUIC — quinn pulls
//! rustls anyway and adds UDP/QUIC weight; plain TCP+TLS is lighter and
//! simpler for LAN/loopback, helping the <=8MiB idle-RAM target.
use crate::proto::Envelope;
use crate::protocol::{decode_envelope, encode_envelope, frame_bytes, parse_frame_len};
use crate::{CoreError, CoreResult};
use std::sync::Arc;
use std::time::Duration;
use tokio::io::{AsyncRead, AsyncReadExt, AsyncWrite, AsyncWriteExt};
use tokio::net::TcpStream;

pub async fn write_frame<W: AsyncWrite + Unpin>(
    writer: &mut W,
    payload: &[u8],
) -> CoreResult<()> {
    let framed = frame_bytes(payload)?;
    writer.write_all(&framed).await?;
    writer.flush().await?;
    Ok(())
}

pub async fn read_frame<R: AsyncRead + Unpin>(reader: &mut R) -> CoreResult<Vec<u8>> {
    let mut header = [0u8; 4];
    reader.read_exact(&mut header).await?;
    // Length checked against 2 MiB before allocating the payload.
    let len = parse_frame_len(header)?;
    let mut payload = vec![0u8; len];
    reader.read_exact(&mut payload).await?;
    Ok(payload)
}

pub async fn write_envelope<W: AsyncWrite + Unpin>(
    writer: &mut W,
    env: &Envelope,
) -> CoreResult<()> {
    let payload = encode_envelope(env)?;
    write_frame(writer, &payload).await
}

pub async fn read_envelope<R: AsyncRead + Unpin>(reader: &mut R) -> CoreResult<Envelope> {
    let payload = read_frame(reader).await?;
    decode_envelope(&payload)
}

pub async fn connect_tcp(addr: &str) -> CoreResult<TcpStream> {
    let stream = TcpStream::connect(addr).await?;
    stream.set_nodelay(true)?;
    Ok(stream)
}

/// Exponential backoff policy: base, doubling, capped. Deterministic
/// (no jitter crate); callers may add their own jitter.
#[derive(Debug, Clone)]
pub struct Backoff {
    pub base: Duration,
    pub max: Duration,
    attempt: u32,
}

impl Backoff {
    pub fn new(base: Duration, max: Duration) -> Self {
        Self {
            base,
            max,
            attempt: 0,
        }
    }

    pub fn next_delay(&mut self) -> Duration {
        let factor = 1u32.checked_shl(self.attempt.min(20)).unwrap_or(1 << 20);
        let delay = self.base.saturating_mul(factor).min(self.max);
        self.attempt = self.attempt.saturating_add(1);
        delay
    }

    pub fn reset(&mut self) {
        self.attempt = 0;
    }

    pub fn attempt(&self) -> u32 {
        self.attempt
    }
}

impl Default for Backoff {
    fn default() -> Self {
        Self::new(Duration::from_millis(250), Duration::from_secs(30))
    }
}

/// Connect with exponential-backoff retries (max_attempts total tries).
pub async fn connect_with_backoff(
    addr: &str,
    mut backoff: Backoff,
    max_attempts: u32,
) -> CoreResult<TcpStream> {
    let mut last_err: Option<std::io::Error> = None;
    for attempt in 0..max_attempts.max(1) {
        match connect_tcp(addr).await {
            Ok(stream) => return Ok(stream),
            Err(CoreError::Io(e)) => {
                tracing::warn!(attempt, error = %e, "connect failed, backing off");
                last_err = Some(e);
                if attempt + 1 < max_attempts {
                    tokio::time::sleep(backoff.next_delay()).await;
                }
            }
            Err(other) => return Err(other),
        }
    }
    match last_err {
        Some(e) => Err(CoreError::Io(e)),
        None => Err(CoreError::Transport("connect failed".into())),
    }
}

/// TLS 1.3 server config from DER cert chain + DER private key.
/// rustls 0.23 with the ring provider; TLS1.2 also enabled by feature
/// for compatibility, 1.3 is preferred by rustls by default.
#[allow(deprecated)] // ring provider chosen deliberately: lighter than aws-lc-rs
pub fn tls_server_config(
    cert_chain_der: Vec<Vec<u8>>,
    key_der: Vec<u8>,
) -> CoreResult<Arc<rustls::ServerConfig>> {
    let certs: Vec<rustls::pki_types::CertificateDer<'static>> = cert_chain_der
        .into_iter()
        .map(rustls::pki_types::CertificateDer::from)
        .collect();
    let key = rustls::pki_types::PrivateKeyDer::try_from(key_der)
        .map_err(|e| CoreError::Transport(format!("bad private key DER: {e}")))?;
    let provider = Arc::new(rustls::crypto::ring::default_provider());
    let config = rustls::ServerConfig::builder_with_provider(provider)
        .with_protocol_versions(&[&rustls::version::TLS13])
        .map_err(|e| CoreError::Transport(format!("tls versions: {e}")))?
        .with_no_client_auth()
        .with_single_cert(certs, key)
        .map_err(|e| CoreError::Transport(format!("tls server config: {e}")))?;
    Ok(Arc::new(config))
}

/// TLS client config trusting exactly the given root DER certificates
/// (paired-device pinning model, no public WebPKI roots loaded).
#[allow(deprecated)] // ring provider chosen deliberately: lighter than aws-lc-rs
pub fn tls_client_config(
    root_certs_der: Vec<Vec<u8>>,
) -> CoreResult<Arc<rustls::ClientConfig>> {
    let mut roots = rustls::RootCertStore::empty();
    for der in root_certs_der {
        roots
            .add(rustls::pki_types::CertificateDer::from(der))
            .map_err(|e| CoreError::Transport(format!("bad root cert: {e}")))?;
    }
    let provider = Arc::new(rustls::crypto::ring::default_provider());
    let config = rustls::ClientConfig::builder_with_provider(provider)
        .with_protocol_versions(&[&rustls::version::TLS13])
        .map_err(|e| CoreError::Transport(format!("tls versions: {e}")))?
        .with_root_certificates(roots)
        .with_no_client_auth();
    Ok(Arc::new(config))
}

pub fn tls_acceptor(config: Arc<rustls::ServerConfig>) -> tokio_rustls::TlsAcceptor {
    tokio_rustls::TlsAcceptor::from(config)
}

pub fn tls_connector(config: Arc<rustls::ClientConfig>) -> tokio_rustls::TlsConnector {
    tokio_rustls::TlsConnector::from(config)
}
