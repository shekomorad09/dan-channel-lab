use std::path::PathBuf;

fn main() -> Result<(), Box<dyn std::error::Error>> {
    let manifest = PathBuf::from(std::env::var("CARGO_MANIFEST_DIR")?);
    let proto_dir = manifest
        .parent()
        .map(|p| p.join("protocol"))
        .ok_or("manifest has no parent")?;
    let proto = proto_dir.join("danchannel.proto");
    println!("cargo:rerun-if-changed={}", proto.display());
    prost_build::compile_protos(&[proto], &[proto_dir])?;
    Ok(())
}
