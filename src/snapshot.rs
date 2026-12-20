//! Single-file, checksummed, local ledger snapshots. The trusted caller grants
//! paths on the command line. Neither an assistant action nor the pilot can
//! select a destination. No open SQLite file is copied with filesystem I/O.
use crate::Result;
use chrono::{DateTime, Utc};
use rusqlite::{
    Connection, MAIN_DB, OpenFlags,
    backup::{Backup, StepResult},
};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use std::{
    fs::{self, File, OpenOptions},
    io::{Read, Seek, Write},
    path::{Path, PathBuf},
};

mod export;
mod protected;
mod windows;
const MAGIC: &[u8; 8] = b"MWBACK01";
const HEADER: usize = 8 + 8 + 8; // versioned magic, UTC seconds, SQLite byte count
const DIGEST: usize = 32;
const LIMIT: usize = 128 * 1024 * 1024;

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct Request {
    version: u32,
    action: Action,
    password: Option<String>,
}

#[derive(Deserialize)]
#[serde(tag = "type", rename_all = "snake_case", deny_unknown_fields)]
enum Action {
    CheckLedger {},
    PreviewExport {},
    SaveExport { reviewed: Review, approve: bool },
    InspectBackup {},
    PreviewBackup {},
    PreviewRestore {},
    SaveBackup { reviewed: Review, approve: bool },
    RestoreCopy { reviewed: Review, approve: bool },
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
struct Review {
    operation: String,
    grant_sha256: String,
    snapshot_sha256: String,
    created_utc_seconds: Option<i64>,
    schema: i32,
    bytes: usize,
    accounts: i64,
    postings: i64,
    latest_posting: Option<String>,
    statements: i64,
    imports: i64,
    scenarios: i64,
    receipt_texts: i64,
    goals: i64,
}

fn hex(data: &[u8]) -> Result<String> {
    Ok(windows::sha256(data)?
        .iter()
        .map(|b| format!("{b:02x}"))
        .collect())
}

fn identity(c: &Connection) -> Result<()> {
    if c.query_row("PRAGMA application_id", [], |r| r.get::<_, i32>(0))? != 0x4D574B31 {
        return Err("This is not a Moneywork ledger.".into());
    }
    crate::currency::validate(c)
}

// Compare mandatory objects and columns to the current empty ledger. Optional
// extension tables, their records and their indexes travel with the image.
fn validate(c: &Connection) -> Result<()> {
    c.execute_batch("PRAGMA trusted_schema=OFF; PRAGMA query_only=ON;")?;
    identity(c)?;
    crate::assistant::audit::validate(c)
}

fn snapshot(path: &Path) -> Result<Vec<u8>> {
    let mut source = Connection::open_with_flags(path, OpenFlags::SQLITE_OPEN_READ_ONLY)?;
    source.execute_batch(
        "PRAGMA trusted_schema=OFF; PRAGMA query_only=ON; PRAGMA busy_timeout=2000;",
    )?;
    let tx = source.transaction()?;
    identity(&tx)?;
    let page: i64 = tx.query_row("PRAGMA page_size", [], |r| r.get(0))?;
    let pages: i64 = tx.query_row("PRAGMA page_count", [], |r| r.get(0))?;
    if page * pages > LIMIT as i64 {
        return Err("This ledger exceeds the 128 MiB snapshot limit.".into());
    }
    let mut staged = Connection::open_in_memory()?;
    staged.pragma_update(None, "page_size", page)?;
    {
        let handle = Backup::new(&tx, &mut staged)?;
        if !matches!(handle.step(-1)?, StepResult::Done) {
            return Err("Ledger busy. Finish the other operation and try again.".into());
        }
    }
    tx.commit()?;
    let contents = staged.serialize(MAIN_DB)?;
    if contents.len() != (page * pages) as usize || contents.len() < 512 {
        return Err("Incomplete SQLite snapshot.".into());
    }
    let mut image = Vec::with_capacity(HEADER + contents.len() + DIGEST);
    image.extend_from_slice(MAGIC);
    image.extend_from_slice(&Utc::now().timestamp().to_le_bytes());
    image.extend_from_slice(&(contents.len() as u64).to_le_bytes());
    image.extend_from_slice(&contents);
    // sqlite.org/c3ref/deserialize.html: a standalone snapshot has no WAL.
    // The backup API already included the committed WAL pages. Normalize the
    // two journal format bytes in this private image only.
    if image[HEADER + 18..HEADER + 20] == [2, 2] {
        image[HEADER + 18..HEADER + 20].fill(1);
    }
    let checksum = windows::sha256(&image)?;
    image.extend_from_slice(&checksum);
    Ok(image)
}

fn read_package(path: &Path) -> Result<Vec<u8>> {
    let mut f = File::open(path)?;
    let n = f.metadata()?.len();
    if !(HEADER as u64 + 512 + DIGEST as u64
        ..=(HEADER + LIMIT + DIGEST + protected::OVERHEAD) as u64)
        .contains(&n)
    {
        return Err("Incomplete or oversized backup.".into());
    }
    let mut image = vec![0; n as usize];
    f.read_exact(&mut image)?;
    if f.read(&mut [0])? != 0 {
        return Err("The file changed. Inspect it again.".into());
    }
    Ok(image)
}

fn inspect(image: &[u8], source: &Path, dest: Option<&Path>, restore: bool) -> Result<Review> {
    if image.len() < HEADER + 512 + DIGEST || &image[..8] != MAGIC {
        return Err("Choose a complete Moneywork backup in the supported format.".into());
    }
    let end = image.len() - DIGEST;
    let data = &image[HEADER..end];
    let len = u64::from_le_bytes(image[16..24].try_into()?);
    if len != data.len() as u64
        || len > LIMIT as u64
        || image[end..] != windows::sha256(&image[..end])?
    {
        return Err("Backup length or checksum failed. Use another backup.".into());
    }
    let created = DateTime::<Utc>::from_timestamp(i64::from_le_bytes(image[8..16].try_into()?), 0)
        .ok_or("Invalid snapshot date.")?
        .timestamp();
    // Permit local-time conversion by the Windows DateTime control, even at UTC+14.
    if !(0..=253_402_214_399).contains(&created) {
        return Err("Snapshot date is outside the supported desktop range.".into());
    }
    if &data[..16] != b"SQLite format 3\0" || data[18..20] != [1, 1] {
        return Err("Backup does not contain a standalone SQLite image.".into());
    }
    let mut c = Connection::open_in_memory()?;
    c.deserialize_read_exact(MAIN_DB, data, data.len(), true)?;
    validate(&c)?;
    let bytes: i64 = c.query_row(
        "SELECT page_size * page_count FROM pragma_page_size, pragma_page_count",
        [],
        |r| r.get(0),
    )?;
    if bytes != len as i64 {
        return Err("Backup contains an incomplete page or extra data.".into());
    }
    let count =
        |table: &str| c.query_row(&format!("SELECT count(*) FROM {table}"), [], |r| r.get(0));
    let goals = if c
        .prepare("SELECT 1 FROM sqlite_schema WHERE type='table' AND name='goal_reservations'")?
        .exists([])?
    {
        c.query_row(
            "SELECT count(DISTINCT account_id || ':' || goal_key) FROM goal_reservations",
            [],
            |r| r.get(0),
        )?
    } else {
        0
    };
    let grant_sha256 = hex(&serde_json::to_vec(&(source, dest))?)?;
    Ok(Review {
        operation: if !restore {
            "backup"
        } else if dest.is_some() {
            "restore"
        } else {
            "inspect"
        }
        .into(),
        grant_sha256,
        snapshot_sha256: hex(data)?,
        created_utc_seconds: restore.then_some(created),
        schema: crate::currency::version(&c)?,
        bytes: data.len(),
        accounts: count("accounts")?,
        postings: count("entries")?,
        latest_posting: c.query_row("SELECT max(date) FROM entries", [], |r| r.get(0))?,
        statements: count("statements")?,
        imports: count("import_batches")?,
        scenarios: count("scenarios")?,
        receipt_texts: count("receipt_evidence")?,
        goals,
    })
}

fn vacant(path: &Path) -> Result<()> {
    for suffix in ["", "-journal", "-shm", "-wal"] {
        let mut name = path.as_os_str().to_os_string();
        name.push(suffix);
        match fs::symlink_metadata(name) {
            Err(e) if e.kind() == std::io::ErrorKind::NotFound => (),
            _ => {
                return Err(
                    "That name or its journal is already in use. Choose a new filename.".into(),
                );
            }
        }
    }
    Ok(())
}

struct PartialFile {
    path: PathBuf,
    published: bool,
}
impl Drop for PartialFile {
    fn drop(&mut self) {
        if !self.published {
            let _ = fs::remove_file(&self.path);
        }
    }
}

// Verify every byte after flushing, then rename in the destination directory.
// An interrupted write can leave only a clearly marked .partial there.
fn publish(path: &Path, bytes: &[u8]) -> Result<()> {
    stage(path, bytes, |f| f.write_all(bytes))
}

fn stage(
    path: &Path,
    bytes: &[u8],
    write: impl FnOnce(&mut File) -> std::io::Result<()>,
) -> Result<()> {
    use std::os::windows::fs::OpenOptionsExt;
    vacant(path)?;
    let temp = path.with_file_name(format!(
        ".moneywork-{}-{}.partial",
        std::process::id(),
        Utc::now().timestamp_nanos_opt().ok_or("Clock error.")?
    ));
    // Drop the handle before the guard removes an unfinished file on error.
    let mut cleanup;
    let mut f = OpenOptions::new()
        .read(true)
        .write(true)
        .create_new(true)
        .share_mode(4)
        .open(&temp)?;
    cleanup = PartialFile {
        path: temp,
        published: false,
    };
    write(&mut f)?;
    f.sync_all()?;
    f.rewind()?;
    let mut check = [0u8; 32768];
    for chunk in bytes.chunks(check.len()) {
        f.read_exact(&mut check[..chunk.len()])?;
        if &check[..chunk.len()] != chunk {
            return Err("Written copy failed verification.".into());
        }
    }
    if f.metadata()?.len() != bytes.len() as u64 {
        return Err("Incomplete written copy.".into());
    }
    vacant(path)?;
    windows::publish(&cleanup.path, path)?;
    cleanup.published = true;
    Ok(())
}

fn execute(paths: &[PathBuf], req: Request) -> Result<Value> {
    if req.version != 1 {
        return Err("Unsupported snapshot contract version.".into());
    }
    let password = req.password.map(zeroize::Zeroizing::new);
    let password = password.as_ref().map(|p| p.as_str());
    let exporting = matches!(
        req.action,
        Action::PreviewExport {} | Action::SaveExport { .. }
    );
    let check = matches!(req.action, Action::CheckLedger {});
    if (exporting || check) && password.is_some() {
        return Err("Password protection is available for backups only.".into());
    }
    let (restore, inspect_only, commit) = match req.action {
        Action::CheckLedger {} => (false, true, None),
        Action::PreviewExport {} => (false, false, None),
        Action::SaveExport { reviewed, approve } => (false, false, Some((reviewed, approve))),
        Action::InspectBackup {} => (true, true, None),
        Action::PreviewBackup {} => (false, false, None),
        Action::PreviewRestore {} => (true, false, None),
        Action::SaveBackup { reviewed, approve } => (false, false, Some((reviewed, approve))),
        Action::RestoreCopy { reviewed, approve } => (true, false, Some((reviewed, approve))),
    };
    if paths.len() != if inspect_only { 1 } else { 2 } {
        return Err(
            "Supply only the approved local source and, for a copy, one new destination.".into(),
        );
    }
    if matches!(commit, Some((_, false))) {
        return Err("Explicit approval required.".into());
    }
    let source = &paths[0];
    let dest = paths.get(1).map(PathBuf::as_path);
    windows::local(source, true)?;
    let ext = |p: &Path, s: &str| {
        p.extension()
            .and_then(|v| v.to_str())
            .is_some_and(|v| v.eq_ignore_ascii_case(s))
    };
    if !ext(source, if restore { "mwbackup" } else { "sqlite" }) {
        return Err(
            "Select a .sqlite ledger for backup or a .mwbackup file for restoration.".into(),
        );
    }
    if let Some(path) = dest {
        windows::local(path, false)?;
        vacant(path)?;
        if exporting && !ext(path, "json") {
            return Err("Choose a new .json file for export.".into());
        }
        if !exporting && !ext(path, if restore { "sqlite" } else { "mwbackup" }) {
            return Err(
                "Choose a new .mwbackup for backup or a new .sqlite for restoration.".into(),
            );
        }
    }
    let image = if restore {
        protected::open(read_package(source)?, password)?
    } else {
        snapshot(source)?
    };
    let mut review = inspect(&image, source, dest, restore)?;
    if exporting {
        review.operation = "export".into();
    }
    if check {
        review.operation = "check".into();
    }
    if password.is_some() {
        review.operation.push_str("_encrypted");
    }
    let saved = commit.is_some();
    if let Some((expected, true)) = commit {
        if expected != review {
            return Err("The reviewed file or destination changed. Preview again.".into());
        }
        let path = dest.ok_or("Missing destination.")?;
        let output;
        let bytes = if exporting {
            output = export::document(&image)?;
            &output[..]
        } else if restore {
            &image[HEADER..image.len() - DIGEST]
        } else if let Some(secret) = password {
            output = protected::seal(&image, secret)?;
            &output[..]
        } else {
            &image[..]
        };
        publish(path, bytes)?;
    }
    Ok(json!({"review":review,"published":saved}))
}

pub fn run(argument_offset: usize) -> Result<Value> {
    let paths = std::env::args_os()
        .skip(argument_offset)
        .map(PathBuf::from)
        .collect::<Vec<_>>();
    let mut input = zeroize::Zeroizing::new(Vec::new());
    std::io::stdin().take(16385).read_to_end(&mut input)?;
    if input.len() > 16384 {
        return Err("Snapshot request too large.".into());
    }
    let request = serde_json::from_slice(&input).map_err(|_| "Invalid v1 snapshot request.")?;
    execute(&paths, request).map_err(|err| {
        if err.is::<rusqlite::Error>() {
            "SQLite could not read or verify this ledger. Check integrity and retry when idle."
                .into()
        } else if err.is::<std::io::Error>() {
            "File operation failed. Check permissions, space and the selected local paths.".into()
        } else {
            err
        }
    })
}

#[cfg(test)]
mod tests;
