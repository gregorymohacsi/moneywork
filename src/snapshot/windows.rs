//! Windows 10+ local filesystem and system SHA-256 support.
use crate::Result;
use std::{
    ffi::c_void,
    fs,
    os::windows::{ffi::OsStrExt, fs::MetadataExt},
    path::Path,
};

#[link(name = "bcrypt")]
unsafe extern "system" {
    fn BCryptHash(
        algorithm: *mut c_void,
        secret: *const u8,
        secret_len: u32,
        input: *const u8,
        input_len: u32,
        output: *mut u8,
        output_len: u32,
    ) -> i32;
}
#[link(name = "kernel32")]
unsafe extern "system" {
    fn GetDriveTypeW(root: *const u16) -> u32;
    fn MoveFileExW(src: *const u16, dest: *const u16, flags: u32) -> i32;
}

pub(super) fn sha256(data: &[u8]) -> Result<[u8; 32]> {
    // BCRYPT_SHA256_ALG_HANDLE from the Windows SDK bcrypt.h. No key material.
    let mut out = [0u8; 32];
    let n = data.len().try_into()?;
    // SAFETY: input/output buffers remain live through the synchronous call.
    let rc = unsafe {
        BCryptHash(
            0x41usize as *mut c_void,
            std::ptr::null(),
            0,
            data.as_ptr(),
            n,
            out.as_mut_ptr(),
            32,
        )
    };
    if rc < 0 {
        return Err("Windows could not calculate the snapshot checksum.".into());
    }
    Ok(out)
}

fn wide(p: &Path) -> Vec<u16> {
    p.as_os_str().encode_wide().chain([0]).collect()
}

pub(super) fn publish(src: &Path, dest: &Path) -> Result<()> {
    let (a, b) = (wide(src), wide(dest));
    // SAFETY: nul-terminated names in the same directory. MOVEFILE_WRITE_THROUGH
    // alone, deliberately without REPLACE_EXISTING or cross-volume copying.
    if unsafe { MoveFileExW(a.as_ptr(), b.as_ptr(), 8) } == 0 {
        return Err("Could not publish a new file. Check the name and folder.".into());
    }
    Ok(())
}

pub(super) fn local(p: &Path, source: bool) -> Result<()> {
    let s = p.to_str().ok_or("Use a local Unicode filename.")?;
    let bytes = s.as_bytes();
    if bytes.len() < 4
        || !bytes[0].is_ascii_alphabetic()
        || &bytes[1..3] != b":\\"
        || s[3..].split('\\').any(|part| {
            let stem = part
                .split('.')
                .next()
                .unwrap_or("")
                .trim_end()
                .to_ascii_uppercase();
            part.is_empty()
                || part.ends_with([' ', '.'])
                || part
                    .chars()
                    .any(|c| c.is_control() || "<>:\"/|?*".contains(c))
                || matches!(
                    stem.as_str(),
                    "CON" | "PRN" | "AUX" | "NUL" | "CONIN$" | "CONOUT$"
                )
                || ((stem.starts_with("COM") || stem.starts_with("LPT"))
                    && stem.chars().count() == 4
                    && stem.ends_with(|c: char| c.is_ascii_digit() || "¹²³".contains(c)))
        })
    {
        return Err(
            "Choose an absolute local path without devices, aliases or relative segments.".into(),
        );
    }
    let root = wide(Path::new(&s[..3]));
    // SAFETY: NUL-terminated drive root. Refuse remote and unknown volumes.
    if !matches!(unsafe { GetDriveTypeW(root.as_ptr()) }, 2 | 3 | 6) {
        return Err("Choose a local drive.".into());
    }
    let mut part = Path::new(&s[..3]).to_owned();
    for name in s[3..].split('\\') {
        part.push(name);
        if &part == p && !source {
            break;
        }
        let m = fs::symlink_metadata(&part)?;
        if m.file_attributes() & 0x400 != 0
            || (if &part == p {
                !m.is_file()
            } else {
                !m.is_dir()
            })
        {
            return Err(
                "Choose a local folder and regular file without links or reparse points.".into(),
            );
        }
    }
    Ok(())
}
