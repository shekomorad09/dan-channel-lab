//! ed25519 identity (sign/verify) + x25519 session agreement with a
//! blake3 KDF. Entropy comes from the OS: /dev/urandom on unix,
//! BCryptGenRandom (system-preferred RNG) on Windows. No rand crate.
use crate::{CoreError, CoreResult};
use ed25519_dalek::{Signature, Signer, SigningKey, Verifier, VerifyingKey};

pub fn entropy_bytes(out: &mut [u8]) -> CoreResult<()> {
    #[cfg(unix)]
    {
        use std::io::Read;
        let mut f = std::fs::File::open("/dev/urandom")?;
        f.read_exact(out)?;
        Ok(())
    }
    #[cfg(windows)]
    {
        // BCRYPT_USE_SYSTEM_PREFERRED_RNG = 0x00000002, algorithm = NULL.
        #[link(name = "bcrypt")]
        extern "system" {
            fn BCryptGenRandom(
                algorithm: *mut core::ffi::c_void,
                buffer: *mut u8,
                len: u32,
                flags: u32,
            ) -> i32;
        }
        let len = u32::try_from(out.len())
            .map_err(|_| CoreError::Crypto("entropy request too large".into()))?;
        // SAFETY: buffer is valid for `len` bytes; NULL algorithm with the
        // system-preferred flag is the documented BCryptGenRandom usage.
        let status = unsafe {
            BCryptGenRandom(
                core::ptr::null_mut(),
                out.as_mut_ptr(),
                len,
                0x0000_0002,
            )
        };
        if status != 0 {
            return Err(CoreError::Crypto(format!(
                "BCryptGenRandom failed: {status:#x}"
            )));
        }
        Ok(())
    }
    #[cfg(not(any(unix, windows)))]
    {
        let _ = out;
        Err(CoreError::Crypto("no OS entropy source on this platform".into()))
    }
}

pub fn to_hex(bytes: &[u8]) -> String {
    let mut s = String::with_capacity(bytes.len() * 2);
    for b in bytes {
        s.push(char::from_digit(u32::from(b >> 4), 16).unwrap_or('0'));
        s.push(char::from_digit(u32::from(b & 0x0f), 16).unwrap_or('0'));
    }
    s
}

pub fn from_hex(text: &str) -> CoreResult<Vec<u8>> {
    let bytes = text.as_bytes();
    if !bytes.len().is_multiple_of(2) {
        return Err(CoreError::Crypto("hex length must be even".into()));
    }
    let mut out = Vec::with_capacity(bytes.len() / 2);
    let mut i = 0;
    while i < bytes.len() {
        let hi = hex_val(bytes[i])?;
        let lo = hex_val(bytes[i + 1])?;
        out.push((hi << 4) | lo);
        i += 2;
    }
    Ok(out)
}

fn hex_val(b: u8) -> CoreResult<u8> {
    match b {
        b'0'..=b'9' => Ok(b - b'0'),
        b'a'..=b'f' => Ok(b - b'a' + 10),
        b'A'..=b'F' => Ok(b - b'A' + 10),
        _ => Err(CoreError::Crypto("invalid hex digit".into())),
    }
}

/// ed25519 identity. The seed never leaves this struct except via
/// `seed_bytes` for explicit local storage by the caller.
pub struct Identity {
    signing: SigningKey,
}

impl Identity {
    pub fn generate() -> CoreResult<Self> {
        let mut seed = [0u8; 32];
        entropy_bytes(&mut seed)?;
        Ok(Self::from_seed(seed))
    }

    pub fn from_seed(seed: [u8; 32]) -> Self {
        Self {
            signing: SigningKey::from_bytes(&seed),
        }
    }

    pub fn seed_bytes(&self) -> [u8; 32] {
        self.signing.to_bytes()
    }

    pub fn public_key_bytes(&self) -> [u8; 32] {
        self.signing.verifying_key().to_bytes()
    }

    pub fn public_key_hex(&self) -> String {
        to_hex(&self.public_key_bytes())
    }

    pub fn sign(&self, message: &[u8]) -> [u8; 64] {
        self.signing.sign(message).to_bytes()
    }
}

pub fn verify_signature(
    public_key: &[u8],
    message: &[u8],
    signature: &[u8],
) -> CoreResult<()> {
    let pk: [u8; 32] = public_key
        .try_into()
        .map_err(|_| CoreError::Crypto("public key must be 32 bytes".into()))?;
    let verifying = VerifyingKey::from_bytes(&pk)
        .map_err(|e| CoreError::Crypto(format!("bad public key: {e}")))?;
    let sig = Signature::try_from(signature)
        .map_err(|e| CoreError::Crypto(format!("bad signature: {e}")))?;
    verifying
        .verify(message, &sig)
        .map_err(|_| CoreError::Crypto("signature verification failed".into()))
}

/// x25519 session keypair (static secret from OS entropy).
pub struct SessionKeypair {
    secret: x25519_dalek::StaticSecret,
    public: x25519_dalek::PublicKey,
}

impl SessionKeypair {
    pub fn generate() -> CoreResult<Self> {
        let mut seed = [0u8; 32];
        entropy_bytes(&mut seed)?;
        Ok(Self::from_seed(seed))
    }

    pub fn from_seed(seed: [u8; 32]) -> Self {
        let secret = x25519_dalek::StaticSecret::from(seed);
        let public = x25519_dalek::PublicKey::from(&secret);
        Self { secret, public }
    }

    pub fn public_key_bytes(&self) -> [u8; 32] {
        self.public.to_bytes()
    }

    /// Diffie-Hellman + blake3 KDF. Rejects all-zero shared secrets
    /// (small-order peer public keys).
    pub fn agree(&self, peer_public: &[u8]) -> CoreResult<[u8; 32]> {
        let pk: [u8; 32] = peer_public
            .try_into()
            .map_err(|_| CoreError::Crypto("x25519 public key must be 32 bytes".into()))?;
        let shared = self
            .secret
            .diffie_hellman(&x25519_dalek::PublicKey::from(pk));
        if shared.as_bytes().iter().all(|b| *b == 0) {
            return Err(CoreError::Crypto(
                "x25519 shared secret is all zero (small-order key)".into(),
            ));
        }
        Ok(blake3::derive_key(
            "DanChannel session key v1",
            shared.as_bytes(),
        ))
    }
}

/// Constant-time-ish equality for hashes/nonces (lengths are public).
pub fn ct_eq(a: &[u8], b: &[u8]) -> bool {
    if a.len() != b.len() {
        return false;
    }
    let mut diff = 0u8;
    for (x, y) in a.iter().zip(b.iter()) {
        diff |= x ^ y;
    }
    diff == 0
}

/// Auth fingerprint: blake3(public_key) as lowercase hex.
pub fn fingerprint(public_key: &[u8]) -> String {
    to_hex(blake3::hash(public_key).as_bytes())
}

/// Verify a peer against the paired-fingerprint allowlist. Empty
/// allowlist = not paired (refuse), never accept-all.
pub fn verify_paired(public_key: &[u8], paired: &[String]) -> CoreResult<String> {
    let fp = fingerprint(public_key);
    if paired.iter().any(|f| f.eq_ignore_ascii_case(&fp)) {
        Ok(fp)
    } else {
        Err(CoreError::Rejected(format!(
            "device fingerprint not paired: {fp}"
        )))
    }
}

/// Identity file format (documented, local only):
/// ```text
/// DANCHANNEL-IDENTITY-v1
/// seed_hex=<64 hex chars>
/// public_key_hex=<64 hex chars>
/// fingerprint=<64 hex chars>
/// ```
/// Permissions: on Unix the file is created 0600. On Windows it inherits
/// the folder ACL — keep it in a user-only folder (DPAPI wrapping is a
/// later phase). The seed is a secret: never log or transmit it.
pub fn save_identity(path: &std::path::Path, identity: &Identity) -> CoreResult<()> {
    let text = format!(
        "DANCHANNEL-IDENTITY-v1\nseed_hex={}\npublic_key_hex={}\nfingerprint={}\n",
        to_hex(&identity.seed_bytes()),
        identity.public_key_hex(),
        fingerprint(&identity.public_key_bytes())
    );
    #[cfg(unix)]
    {
        use std::io::Write;
        use std::os::unix::fs::OpenOptionsExt;
        let mut f = std::fs::OpenOptions::new()
            .write(true)
            .create_new(true)
            .mode(0o600)
            .open(path)?;
        f.write_all(text.as_bytes())?;
        Ok(())
    }
    #[cfg(not(unix))]
    {
        // create_new: never overwrite an existing identity silently.
        use std::io::Write;
        let mut f = std::fs::OpenOptions::new()
            .write(true)
            .create_new(true)
            .open(path)?;
        f.write_all(text.as_bytes())?;
        Ok(())
    }
}

pub fn load_identity(path: &std::path::Path) -> CoreResult<Identity> {
    let text = std::fs::read_to_string(path)?;
    let mut seed_hex: Option<String> = None;
    for line in text.lines() {
        if let Some(v) = line.strip_prefix("seed_hex=") {
            seed_hex = Some(v.trim().to_string());
        }
    }
    let seed_hex = seed_hex
        .ok_or_else(|| CoreError::Crypto("identity file missing seed_hex".into()))?;
    let seed = from_hex(&seed_hex)?;
    let seed: [u8; 32] = seed
        .try_into()
        .map_err(|_| CoreError::Crypto("identity seed must be 32 bytes".into()))?;
    Ok(Identity::from_seed(seed))
}
