//! Versioned backup envelope. The existing MWBACK01 payload stays intact.
//! No filenames, database bytes or account counts in the public header.
use super::Result;
use aes_gcm::{
    Aes256Gcm, KeyInit, Nonce,
    aead::{Aead, OsRng, Payload, rand_core::RngCore},
};
use argon2::{Algorithm, Argon2, Params, Version};
use zeroize::Zeroizing;

const VERSION: &[u8; 8] = b"MWCRYPT1";
const HEADER: usize = 8 + 16 + 12;
pub(super) const OVERHEAD: usize = HEADER + 16;

pub(super) fn encrypted(data: &[u8]) -> bool {
    data.starts_with(VERSION)
}

fn cipher(password: &str, salt: &[u8]) -> Result<Aes256Gcm> {
    if !(12..=256).contains(&password.chars().count()) || password.trim().is_empty() {
        return Err("Choose a backup password of 12 to 256 characters.".into());
    }
    let params = Params::new(65536, 3, 1, Some(32)).map_err(|_| "Invalid backup parameters.")?;
    let mut key = Zeroizing::new([0u8; 32]);
    Argon2::new(Algorithm::Argon2id, Version::V0x13, params)
        .hash_password_into(password.as_bytes(), salt, key.as_mut())
        .map_err(|_| "Cannot prepare the backup key.")?;
    Aes256Gcm::new_from_slice(key.as_ref())
        .map_err(|_| "Cannot initialise backup protection.".into())
}

pub(super) fn seal(image: &[u8], password: &str) -> Result<Vec<u8>> {
    let mut header = [0u8; HEADER];
    header[..8].copy_from_slice(VERSION);
    OsRng
        .try_fill_bytes(&mut header[8..])
        .map_err(|_| "Windows randomness unavailable.")?;
    let encrypted = cipher(password, &header[8..24])?
        .encrypt(
            Nonce::from_slice(&header[24..]),
            Payload {
                msg: image,
                aad: &header,
            },
        )
        .map_err(|_| "Could not encrypt backup.")?;
    let mut out = Vec::with_capacity(image.len() + OVERHEAD);
    out.extend_from_slice(&header);
    out.extend_from_slice(&encrypted);
    Ok(out)
}

pub(super) fn open(bytes: Vec<u8>, password: Option<&str>) -> Result<Vec<u8>> {
    if !encrypted(&bytes) {
        if password.is_some() {
            return Err("Expected a password-protected backup.".into());
        }
        return Ok(bytes);
    }
    let password = password.ok_or("Enter the password for this encrypted backup.")?;
    if bytes.len() < OVERHEAD {
        return Err("Incomplete encrypted backup.".into());
    }
    let (header, body) = bytes.split_at(HEADER);
    cipher(password, &header[8..24])?
        .decrypt(
            Nonce::from_slice(&header[24..]),
            Payload {
                msg: body,
                aad: header,
            },
        )
        .map_err(|_| "Incorrect password or damaged backup.".into())
}
