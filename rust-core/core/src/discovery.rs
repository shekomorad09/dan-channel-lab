//! Discovery: mDNS (UDP multicast) service `_danchannel._udp.local.`
//! with TXT records name/os, plus a manual peer-list fallback for
//! networks where multicast is blocked.
use crate::{CoreError, CoreResult};
use std::collections::HashMap;
use std::time::Duration;

pub const SERVICE_TYPE: &str = "_danchannel._udp.local.";

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Peer {
    pub device_name: String,
    pub host: String,
    pub addresses: Vec<String>,
    pub port: u16,
    pub os: String,
    pub fingerprint: String,
}

/// Manual peer list fallback (config/static peers, tests).
#[derive(Debug, Default, Clone)]
pub struct PeerList {
    peers: Vec<Peer>,
}

impl PeerList {
    pub fn new() -> Self {
        Self::default()
    }

    pub fn add(&mut self, peer: Peer) {
        self.peers
            .retain(|p| !(p.device_name == peer.device_name && p.port == peer.port));
        self.peers.push(peer);
    }

    pub fn all(&self) -> &[Peer] {
        &self.peers
    }

    pub fn find(&self, device_name: &str) -> Option<&Peer> {
        self.peers.iter().find(|p| p.device_name == device_name)
    }
}

pub struct MdnsDiscovery {
    daemon: mdns_sd::ServiceDaemon,
}

impl MdnsDiscovery {
    pub fn new() -> CoreResult<Self> {
        let daemon = mdns_sd::ServiceDaemon::new()
            .map_err(|e| CoreError::Discovery(format!("mdns daemon: {e}")))?;
        Ok(Self { daemon })
    }

    /// Register this device. TXT records: name, os, fingerprint.
    pub fn register(
        &self,
        instance_name: &str,
        host_name: &str,
        ip: &str,
        port: u16,
        os: &str,
        fingerprint: &str,
    ) -> CoreResult<()> {
        let mut properties = HashMap::new();
        properties.insert("name".to_string(), instance_name.to_string());
        properties.insert("os".to_string(), os.to_string());
        properties.insert("fingerprint".to_string(), fingerprint.to_string());
        let info = mdns_sd::ServiceInfo::new(
            SERVICE_TYPE,
            instance_name,
            host_name,
            ip,
            port,
            Some(properties),
        )
        .map_err(|e| CoreError::Discovery(format!("mdns service info: {e}")))?;
        self.daemon
            .register(info)
            .map_err(|e| CoreError::Discovery(format!("mdns register: {e}")))
    }

    /// Browse for peers for up to `timeout`, collecting resolved ones.
    pub fn browse_once(&self, timeout: Duration) -> CoreResult<Vec<Peer>> {
        let receiver = self
            .daemon
            .browse(SERVICE_TYPE)
            .map_err(|e| CoreError::Discovery(format!("mdns browse: {e}")))?;
        let deadline = std::time::Instant::now() + timeout;
        let mut peers = Vec::new();
        loop {
            let remaining = deadline.saturating_duration_since(std::time::Instant::now());
            if remaining.is_zero() {
                break;
            }
            match receiver.recv_timeout(remaining) {
                Ok(mdns_sd::ServiceEvent::ServiceResolved(info)) => {
                    let props = info.get_properties();
                    let get = |key: &str| -> String {
                        props
                            .get_property_val_str(key)
                            .unwrap_or_default()
                            .to_string()
                    };
                    peers.push(Peer {
                        device_name: {
                            let n = get("name");
                            if n.is_empty() {
                                info.get_fullname().to_string()
                            } else {
                                n
                            }
                        },
                        host: info.get_hostname().to_string(),
                        addresses: info
                            .get_addresses()
                            .iter()
                            .map(|a| a.to_string())
                            .collect(),
                        port: info.get_port(),
                        os: get("os"),
                        fingerprint: get("fingerprint"),
                    });
                }
                Ok(_) => {}
                Err(_) => break,
            }
        }
        let _ = self.daemon.stop_browse(SERVICE_TYPE);
        Ok(peers)
    }

    pub fn shutdown(self) {
        let _ = self.daemon.shutdown();
    }
}

pub fn local_os_name() -> &'static str {
    if cfg!(windows) {
        "windows"
    } else if cfg!(target_os = "android") {
        "android"
    } else if cfg!(target_os = "ios") {
        "ios"
    } else {
        "linux"
    }
}
