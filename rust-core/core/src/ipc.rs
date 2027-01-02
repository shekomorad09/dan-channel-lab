//! Local IPC between core and window: Unix Domain Sockets on Linux,
//! Named Pipes on Windows (tokio `net` feature), framed envelopes
//! (4-byte BE length, Max Frame 2 MiB). Loopback TCP fallback included.
use crate::proto::Envelope;
use crate::transport::{connect_tcp, read_envelope, write_envelope};
use crate::{CoreError, CoreResult};

/// Default IPC endpoint: socket path on Unix, pipe name on Windows.
pub fn default_endpoint() -> &'static str {
    #[cfg(windows)]
    {
        r"\\.\pipe\danchannel"
    }
    #[cfg(not(windows))]
    {
        "/tmp/danchannel.sock"
    }
}

/// Send one envelope over loopback TCP and read the response envelope.
pub async fn send_via_loopback(addr: &str, env: &Envelope) -> CoreResult<Envelope> {
    let mut stream = connect_tcp(addr).await?;
    write_envelope(&mut stream, env).await?;
    read_envelope(&mut stream).await
}

#[cfg(unix)]
pub async fn serve_once_unix<F>(socket_path: &str, handler: F) -> CoreResult<()>
where
    F: FnOnce(Envelope) -> Envelope,
{
    let _ = std::fs::remove_file(socket_path);
    let listener = tokio::net::UnixListener::bind(socket_path)?;
    let (mut stream, _addr) = listener.accept().await?;
    let request = read_envelope(&mut stream).await?;
    let response = handler(request);
    write_envelope(&mut stream, &response).await?;
    let _ = std::fs::remove_file(socket_path);
    Ok(())
}

#[cfg(unix)]
pub async fn send_via_unix(socket_path: &str, env: &Envelope) -> CoreResult<Envelope> {
    let mut stream = tokio::net::UnixStream::connect(socket_path).await?;
    write_envelope(&mut stream, env).await?;
    read_envelope(&mut stream).await
}

#[cfg(windows)]
pub async fn serve_once_named_pipe<F>(pipe_name: &str, handler: F) -> CoreResult<()>
where
    F: FnOnce(Envelope) -> Envelope,
{
    use tokio::net::windows::named_pipe::ServerOptions;
    let mut server = ServerOptions::new()
        .first_pipe_instance(true)
        .create(pipe_name)?;
    server.connect().await?;
    let request = read_envelope(&mut server).await?;
    let response = handler(request);
    write_envelope(&mut server, &response).await?;
    Ok(())
}

#[cfg(windows)]
pub async fn send_via_named_pipe(pipe_name: &str, env: &Envelope) -> CoreResult<Envelope> {
    use tokio::net::windows::named_pipe::ClientOptions;
    let mut client = ClientOptions::new().open(pipe_name)?;
    write_envelope(&mut client, env).await?;
    read_envelope(&mut client).await
}

/// Platform IPC send: UDS on Unix, Named Pipe on Windows.
pub async fn send_local(endpoint: &str, env: &Envelope) -> CoreResult<Envelope> {
    #[cfg(unix)]
    {
        send_via_unix(endpoint, env).await
    }
    #[cfg(windows)]
    {
        send_via_named_pipe(endpoint, env).await
    }
    #[cfg(not(any(unix, windows)))]
    {
        let _ = (endpoint, env);
        Err(CoreError::Transport(
            "local IPC unsupported on this platform".into(),
        ))
    }
}
