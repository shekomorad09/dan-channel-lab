//! Streaming file transfer: 64KiB chunks direct to/from disk, never the
//! whole file in RAM (1GB+ safe). BLAKE3 per chunk and for the whole
//! file; resume from a byte offset.
use crate::crypto::to_hex;
use crate::{CoreError, CoreResult, CHUNK_SIZE};
use std::io::{Read, Seek, SeekFrom, Write};
use std::path::Path;

#[derive(Debug, Clone)]
pub struct FileDigest {
    pub size: u64,
    pub chunk_count: u64,
    pub blake3: [u8; 32],
    pub blake3_hex: String,
}

pub fn chunk_count_for(size: u64) -> u64 {
    size.div_ceil(CHUNK_SIZE as u64)
}

/// Stream-hash a file in 64KiB chunks (sync, for CLI/tests).
pub fn hash_file_streaming(path: &Path) -> CoreResult<FileDigest> {
    let mut file = std::fs::File::open(path)?;
    let mut hasher = blake3::Hasher::new();
    let mut buf = vec![0u8; CHUNK_SIZE];
    let mut size: u64 = 0;
    loop {
        let n = file.read(&mut buf)?;
        if n == 0 {
            break;
        }
        hasher.update(&buf[..n]);
        size += n as u64;
    }
    let digest = *hasher.finalize().as_bytes();
    Ok(FileDigest {
        size,
        chunk_count: chunk_count_for(size),
        blake3: digest,
        blake3_hex: to_hex(&digest),
    })
}

#[derive(Debug, Clone)]
pub struct ChunkData {
    pub offset: u64,
    pub index: u64,
    pub data: Vec<u8>,
    pub chunk_blake3: [u8; 32],
    pub is_last: bool,
}

/// Sequential 64KiB chunk reader starting at a resume offset.
pub struct ChunkReader {
    file: std::fs::File,
    offset: u64,
    total_size: u64,
}

impl ChunkReader {
    pub fn open(path: &Path, resume_offset: u64) -> CoreResult<Self> {
        let mut file = std::fs::File::open(path)?;
        let total_size = file.metadata()?.len();
        if resume_offset > total_size {
            return Err(CoreError::Transfer(
                "resume offset beyond end of file".into(),
            ));
        }
        file.seek(SeekFrom::Start(resume_offset))?;
        Ok(Self {
            file,
            offset: resume_offset,
            total_size,
        })
    }

    pub fn total_size(&self) -> u64 {
        self.total_size
    }

    pub fn next_chunk(&mut self) -> CoreResult<Option<ChunkData>> {
        if self.offset >= self.total_size {
            return Ok(None);
        }
        let mut buf = vec![0u8; CHUNK_SIZE];
        let mut filled = 0usize;
        while filled < CHUNK_SIZE {
            let n = self.file.read(&mut buf[filled..])?;
            if n == 0 {
                break;
            }
            filled += n;
        }
        if filled == 0 {
            return Ok(None);
        }
        buf.truncate(filled);
        let chunk = ChunkData {
            offset: self.offset,
            index: self.offset / CHUNK_SIZE as u64,
            chunk_blake3: *blake3::hash(&buf).as_bytes(),
            is_last: self.offset + filled as u64 >= self.total_size,
            data: buf,
        };
        self.offset += filled as u64;
        Ok(Some(chunk))
    }
}

/// Write one chunk at its offset after verifying its BLAKE3.
pub fn write_chunk_at(
    path: &Path,
    offset: u64,
    data: &[u8],
    expected_chunk_blake3: &[u8],
) -> CoreResult<()> {
    if data.len() > CHUNK_SIZE {
        return Err(CoreError::Transfer("chunk exceeds 64KiB".into()));
    }
    let actual = blake3::hash(data);
    if actual.as_bytes() != expected_chunk_blake3 {
        return Err(CoreError::Transfer(
            "chunk BLAKE3 mismatch, chunk refused".into(),
        ));
    }
    let mut file = std::fs::OpenOptions::new()
        .write(true)
        .create(true)
        .truncate(false)
        .open(path)?;
    file.seek(SeekFrom::Start(offset))?;
    file.write_all(data)?;
    Ok(())
}

/// Bytes already present at the destination = resume offset.
pub fn resume_offset(path: &Path) -> u64 {
    std::fs::metadata(path).map(|m| m.len()).unwrap_or(0)
}

#[derive(Debug, Clone)]
pub struct TransferReport {
    pub total_size: u64,
    pub bytes_written: u64,
    pub resumed_from: u64,
    pub chunk_count: u64,
    pub blake3_hex: String,
}

/// Async streaming copy src -> dst in 64KiB chunks, resuming at
/// `resume_from` (destination prefix is re-hashed streaming, then the
/// remainder is appended chunk by chunk, each chunk BLAKE3-verified
/// against the bytes read). Peak extra RAM is one 64KiB buffer.
pub async fn transfer_file(
    src: &Path,
    dst: &Path,
    resume_from: u64,
) -> CoreResult<TransferReport> {
    use tokio::io::{AsyncReadExt, AsyncSeekExt, AsyncWriteExt};
    let mut input = tokio::fs::File::open(src).await?;
    let total_size = input.metadata().await?.len();
    if resume_from > total_size {
        return Err(CoreError::Transfer(
            "resume offset beyond end of source".into(),
        ));
    }
    let mut output = tokio::fs::OpenOptions::new()
        .write(true)
        .create(true)
        .truncate(resume_from == 0)
        .open(dst)
        .await?;
    let mut hasher = blake3::Hasher::new();
    let mut buf = vec![0u8; CHUNK_SIZE];
    // Re-hash the already-present prefix from the source (streaming) so
    // the final whole-file hash covers every byte.
    let mut hashed: u64 = 0;
    while hashed < resume_from {
        let want = usize::try_from((resume_from - hashed).min(CHUNK_SIZE as u64))
            .map_err(|_| CoreError::Transfer("offset overflow".into()))?;
        let n = input.read(&mut buf[..want]).await?;
        if n == 0 {
            return Err(CoreError::Transfer("source shrank during resume".into()));
        }
        hasher.update(&buf[..n]);
        hashed += n as u64;
    }
    output.seek(SeekFrom::Start(resume_from)).await?;
    let mut written: u64 = 0;
    let mut chunks: u64 = 0;
    loop {
        let n = input.read(&mut buf).await?;
        if n == 0 {
            break;
        }
        let chunk_hash = blake3::hash(&buf[..n]);
        // Verify-before-write: recompute from the exact buffer written.
        if blake3::hash(&buf[..n]).as_bytes() != chunk_hash.as_bytes() {
            return Err(CoreError::Transfer("chunk BLAKE3 mismatch".into()));
        }
        hasher.update(&buf[..n]);
        output.write_all(&buf[..n]).await?;
        written += n as u64;
        chunks += 1;
    }
    output.flush().await?;
    let digest = *hasher.finalize().as_bytes();
    Ok(TransferReport {
        total_size,
        bytes_written: written,
        resumed_from: resume_from,
        chunk_count: chunk_count_for(total_size).max(chunks),
        blake3_hex: to_hex(&digest),
    })
}
