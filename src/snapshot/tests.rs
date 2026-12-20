use super::*;
use std::sync::atomic::{AtomicUsize, Ordering};
static SEQ: AtomicUsize = AtomicUsize::new(0);
struct Sample(PathBuf);
impl Sample {
    fn new() -> Self {
        let dir = std::env::temp_dir().join(format!(
            "MW-restore-{}-{}-{}",
            std::process::id(),
            Utc::now().timestamp_micros(),
            SEQ.fetch_add(1, Ordering::Relaxed)
        ));
        fs::create_dir(&dir).unwrap();
        Self(dir)
    }
    fn file(&self, p: &str) -> PathBuf {
        self.0.join(p)
    }
    fn paths(&self) -> [PathBuf; 2] {
        [
            self.file("Ledger NZ.sqlite"),
            self.file("Dated copy.mwbackup"),
        ]
    }
    fn ledger(&self) -> Connection {
        let c = crate::db(self.paths()[0].to_str().unwrap()).unwrap();
        crate::account(&c, "Fictional", "Everyday", "2027-01-01", 20000).unwrap();
        c
    }
    fn no_stage(&self) {
        assert!(
            !fs::read_dir(&self.0).unwrap().any(|p| p
                .unwrap()
                .path()
                .extension()
                .unwrap_or_default()
                == "partial")
        );
    }
}
impl Drop for Sample {
    fn drop(&mut self) {
        for p in fs::read_dir(&self.0).unwrap() {
            fs::remove_file(p.unwrap().path()).unwrap();
        }
        fs::remove_dir(&self.0).unwrap();
    }
}
fn run(paths: &[PathBuf], action: Action) -> Result<Value> {
    execute(
        paths,
        Request {
            version: 1,
            action,
            password: None,
        },
    )
}
fn preview(paths: &[PathBuf], restore: bool) -> Review {
    let r = run(
        paths,
        if restore {
            Action::PreviewRestore {}
        } else {
            Action::PreviewBackup {}
        },
    )
    .unwrap();
    assert_eq!(r["published"], false);
    serde_json::from_value(r["review"].clone()).unwrap()
}
fn commit(paths: &[PathBuf], reviewed: Review) -> Result<Value> {
    run(
        paths,
        Action::SaveBackup {
            reviewed,
            approve: true,
        },
    )
}

#[test]
fn currency_survives_reopen_and_restore_without_relabelling() {
    let s = Sample::new();
    let paths = s.paths();
    let path = paths[0].to_str().unwrap();
    let c = crate::open_file(path, Some("EUR")).unwrap();
    drop(c);
    assert!(crate::open_file(path, Some("NZD")).is_err());
    let c = crate::db(path).unwrap();
    assert_eq!(crate::currency::code(&c).unwrap(), "EUR");
    crate::account(&c, "Practice", "Everyday", "2027-01-01", 12345).unwrap();
    drop(c);
    let review = preview(&paths, false);
    assert_eq!(review.schema, 5);
    commit(&paths, review).unwrap();
    let out = [paths[1].clone(), s.file("Restored.sqlite")];
    run(
        &out,
        Action::RestoreCopy {
            reviewed: preview(&out, true),
            approve: true,
        },
    )
    .unwrap();
    let restored = crate::db(out[1].to_str().unwrap()).unwrap();
    assert_eq!(crate::currency::code(&restored).unwrap(), "EUR");
    assert_eq!(crate::register(&restored, 1).unwrap()["balance"], 12345);
}

#[test]
fn open_wal_includes_committed_pages_only_and_reopens_as_standalone() {
    let s = Sample::new();
    let paths = s.paths();
    let mut writer = s.ledger();
    writer.execute_batch("PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0;
        INSERT INTO entries(account_id,date,payee,cents,category,kind) VALUES(1,'2027-01-03','Example',-1234,'Test','manual')").unwrap();
    let tx = writer.transaction().unwrap();
    tx.execute("UPDATE entries SET cents=-9999", []).unwrap();
    assert!(s.file("Ledger NZ.sqlite-wal").exists());
    let start = fs::read(&paths[0]).unwrap();
    let log = fs::read(s.file("Ledger NZ.sqlite-wal")).unwrap();
    let r = preview(&paths, false);
    assert_eq!(r.postings, 1);
    let checksum = r.snapshot_sha256.clone();
    commit(&paths, r).unwrap();
    assert_eq!(fs::read(&paths[0]).unwrap(), start);
    assert_eq!(fs::read(s.file("Ledger NZ.sqlite-wal")).unwrap(), log);
    let out = [paths[1].clone(), s.file("Copy.sqlite")];
    let review = preview(&out, true);
    assert_eq!(review.snapshot_sha256, checksum);
    run(
        &out,
        Action::RestoreCopy {
            reviewed: review,
            approve: true,
        },
    )
    .unwrap();
    assert_eq!(hex(&fs::read(&out[1]).unwrap()).unwrap(), checksum);
    let copy = crate::db(out[1].to_str().unwrap()).unwrap();
    assert_eq!(crate::register(&copy, 1).unwrap()["balance"], 18766);
    assert_eq!(
        copy.query_row("PRAGMA journal_mode", [], |r| r.get::<_, String>(0))
            .unwrap(),
        "delete"
    );
    assert!(!s.file("Copy.sqlite-wal").exists());
    s.no_stage();
}

#[test]
fn collision_same_path_or_orphaned_journal_never_gets_replaced() {
    let s = Sample::new();
    let paths = s.paths();
    let _c = s.ledger();
    let original = fs::read(&paths[0]).unwrap();
    assert!(
        run(
            &[paths[0].clone(), paths[0].clone()],
            Action::PreviewBackup {}
        )
        .is_err()
    );
    let r = preview(&paths, false);
    fs::write(&paths[1], b"Keep").unwrap();
    assert!(commit(&paths, r).is_err());
    assert_eq!(fs::read(&paths[1]).unwrap(), b"Keep");
    let a = s.file("occupied.sqlite");
    fs::write(s.file("occupied.sqlite-wal"), b"Keep").unwrap();
    assert!(publish(&a, b"abc").is_err());
    assert!(!a.exists());
    let temp = s.file("sibling.partial");
    fs::write(&temp, b"abc").unwrap();
    assert!(windows::publish(&temp, &paths[0]).is_err());
    assert_eq!(fs::read(&paths[0]).unwrap(), original);
    fs::remove_file(temp).unwrap();
    s.no_stage();
}

#[test]
fn preview_binds_approved_paths_content_and_intent() {
    let s = Sample::new();
    let paths = s.paths();
    let c = s.ledger();
    let r = preview(&paths, false);
    assert!(!paths[1].exists());
    assert!(
        run(
            &paths,
            Action::SaveBackup {
                reviewed: r.clone(),
                approve: false
            }
        )
        .is_err()
    );
    let other = [paths[0].clone(), s.file("other.mwbackup")];
    assert!(commit(&other, r.clone()).is_err());
    assert!(!other[1].exists());
    c.execute("UPDATE accounts SET opening_cents=20001", [])
        .unwrap();
    assert!(commit(&paths, r).is_err());
    assert!(!paths[1].exists());
    commit(&paths, preview(&paths, false)).unwrap();
    let out = [paths[1].clone(), s.file("Copy.sqlite")];
    let r = preview(&out, true);
    assert!(
        run(
            &out,
            Action::RestoreCopy {
                reviewed: r.clone(),
                approve: false
            }
        )
        .is_err()
    );
    c.execute("UPDATE accounts SET opening_cents=20002", [])
        .unwrap();
    fs::write(&out[0], snapshot(&paths[0]).unwrap()).unwrap();
    assert!(
        run(
            &out,
            Action::RestoreCopy {
                reviewed: r,
                approve: true
            }
        )
        .is_err()
    );
    assert!(!out[1].exists());
    s.no_stage();
}

#[test]
fn rejects_partial_damaged_appended_and_wrong_versions() {
    let s = Sample::new();
    let paths = s.paths();
    let c = s.ledger();
    commit(&paths, preview(&paths, false)).unwrap();
    let out = [paths[1].clone(), s.file("Copy.sqlite")];
    let r = preview(&out, true);
    let original = fs::read(&out[0]).unwrap();
    for at in [
        0,
        8,
        20,
        HEADER + 777,
        original.len() - 1,
        original.len(),
        original.len() + 1,
    ] {
        let mut changed = original.clone();
        if at == original.len() {
            changed.pop();
        } else if at > original.len() {
            changed.push(0);
        } else {
            changed[at] ^= 1;
        }
        fs::write(&out[0], changed).unwrap();
        assert!(run(&out[..1], Action::InspectBackup {}).is_err());
        assert!(
            run(
                &out,
                Action::RestoreCopy {
                    reviewed: r.clone(),
                    approve: true
                }
            )
            .is_err()
        );
        assert!(!out[1].exists());
    }
    for (offset, value) in [(60, 99u32), (60, 3), (68, 0)] {
        let mut changed = original.clone();
        changed[HEADER + offset..HEADER + offset + 4].copy_from_slice(&value.to_be_bytes());
        let end = changed.len() - DIGEST;
        let hash = windows::sha256(&changed[..end]).unwrap();
        changed[end..].copy_from_slice(&hash);
        fs::write(&out[0], changed).unwrap();
        assert!(run(&out, Action::PreviewRestore {}).is_err());
    }
    // Even a recomputed outer checksum cannot turn an incomplete page,
    // a WAL-dependent image, or a malformed timestamp into a usable backup.
    for damage in 0..3 {
        let mut changed = original[..original.len() - DIGEST].to_vec();
        match damage {
            0 => {
                changed.push(0);
                let len = (changed.len() - HEADER) as u64;
                changed[16..24].copy_from_slice(&len.to_le_bytes());
            }
            1 => changed[HEADER + 18..HEADER + 20].fill(2),
            _ => changed[8..16].copy_from_slice(&(-1_i64).to_le_bytes()),
        }
        let hash = windows::sha256(&changed).unwrap();
        changed.extend_from_slice(&hash);
        fs::write(&out[0], changed).unwrap();
        assert!(run(&out, Action::PreviewRestore {}).is_err());
        assert!(!out[1].exists());
    }
    c.pragma_update(None, "user_version", 99).unwrap();
    assert!(snapshot(&paths[0]).is_err());
    s.no_stage();
}

#[test]
fn refuses_structurally_incomplete_and_broken_foreign_keys() {
    let s = Sample::new();
    let paths = s.paths();
    let c = s.ledger();
    c.execute_batch("PRAGMA foreign_keys=OFF; INSERT INTO cleared VALUES(88,99)")
        .unwrap();
    assert!(run(&paths, Action::PreviewBackup {}).is_err());
    c.execute_batch("DELETE FROM cleared; DROP INDEX unique_source")
        .unwrap();
    assert!(run(&paths, Action::PreviewBackup {}).is_err());
    c.execute_batch("CREATE UNIQUE INDEX unique_source ON entries(account_id,source_id) WHERE source_id IS NOT NULL; DROP TABLE receipt_evidence")
        .unwrap();
    assert!(run(&paths, Action::PreviewBackup {}).is_err());
    assert!(!paths[1].exists());
}

#[test]
fn partial_failed_or_corrupted_output_cannot_be_published() {
    let s = Sample::new();
    let p = s.file("Unpublished.mwbackup");
    let bytes = b"complete";
    assert!(
        stage(&p, bytes, |f| {
            f.write_all(b"part")?;
            Err(std::io::Error::other("simulated interrupted write"))
        })
        .is_err()
    );
    assert!(!p.exists());
    s.no_stage();
    assert!(stage(&p, bytes, |f| f.write_all(b"part")).is_err());
    assert!(stage(&p, bytes, |f| f.write_all(b"damaged!")).is_err());
    assert!(!p.exists());
    s.no_stage();
    assert!(
        stage(&p, bytes, |f| {
            f.write_all(bytes)?;
            fs::write(&p, b"other")
        })
        .is_err()
    );
    assert_eq!(fs::read(&p).unwrap(), b"other");
    s.no_stage();
}

#[test]
fn snapshot_command_is_bounded_and_never_accepts_json_paths() {
    assert!(
        serde_json::from_value::<Request>(
            json!({"version":1,"action":{"type":"preview_backup","destination":"extra"}})
        )
        .is_err()
    );
    assert!(
        serde_json::from_value::<Request>(
            json!({"version":1,"account_id":1,"action":{"type":"inspect_backup"}})
        )
        .is_err()
    );
    assert!(run(&[], Action::InspectBackup {}).is_err());
    for path in [
        r"file:ab.sqlite",
        r"\\server\x.sqlite",
        r"C:\test\..\other.sqlite",
        r"copy.sqlite",
        r"C:\nul.sqlite",
        r"C:\here:stream.sqlite",
    ] {
        assert!(windows::local(Path::new(path), false).is_err());
    }
    assert_eq!(
        hex(b"abc").unwrap(),
        "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"
    );
}

#[test]
fn password_roundtrip_and_authenticated_failure() {
    let s = Sample::new();
    let paths = s.paths();
    drop(s.ledger());
    let request = |action, p: &str| Request {
        version: 1,
        action,
        password: Some(p.into()),
    };
    let password = "fictional purple lantern";
    let preview = execute(&paths, request(Action::PreviewBackup {}, password)).unwrap();
    let review: Review = serde_json::from_value(preview["review"].clone()).unwrap();
    assert!(commit(&paths, review.clone()).is_err());
    execute(
        &paths,
        request(
            Action::SaveBackup {
                reviewed: review,
                approve: true,
            },
            password,
        ),
    )
    .unwrap();
    let bytes = read_package(&paths[1]).unwrap();
    assert!(protected::encrypted(&bytes));
    assert!(!bytes.windows(9).any(|w| w == b"Fictional"));
    let pair = [paths[1].clone(), s.file("copy.sqlite")];
    assert!(run(&pair, Action::PreviewRestore {}).is_err());
    assert!(
        execute(
            &pair,
            request(Action::PreviewRestore {}, "wrong fictional password")
        )
        .is_err()
    );
    let r = execute(&pair, request(Action::PreviewRestore {}, password)).unwrap();
    let reviewed = serde_json::from_value(r["review"].clone()).unwrap();
    execute(
        &pair,
        request(
            Action::RestoreCopy {
                reviewed,
                approve: true,
            },
            password,
        ),
    )
    .unwrap();
    assert_eq!(
        run(&[pair[1].clone()], Action::CheckLedger {}).unwrap()["review"]["accounts"],
        1
    );
    let mut damaged = bytes;
    damaged[42] ^= 1;
    assert!(protected::open(damaged, Some(password)).is_err());
    s.no_stage();
}

#[test]
fn full_export_has_every_table_and_rejects_stale_review() {
    let s = Sample::new();
    let c = s.ledger();
    c.execute_batch("CREATE TABLE extra(a BLOB,b TEXT); INSERT INTO extra VALUES(x'ff00','Δ');")
        .unwrap();
    let pair = [s.paths()[0].clone(), s.file("out.json")];
    let review = || {
        serde_json::from_value(run(&pair, Action::PreviewExport {}).unwrap()["review"].clone())
            .unwrap()
    };
    let save = |reviewed| {
        run(
            &pair,
            Action::SaveExport {
                reviewed,
                approve: true,
            },
        )
    };
    let stale = review();
    c.execute("UPDATE accounts SET opening_cents=111", [])
        .unwrap();
    assert!(save(stale).is_err());
    assert!(!pair[1].exists());
    let current = review();
    save(current.clone()).unwrap();
    assert!(save(current).is_err());
    let r: Value = serde_json::from_slice(&fs::read(&pair[1]).unwrap()).unwrap();
    let tables = &r["tables"];
    assert_eq!(tables["accounts"][0]["opening_cents"], 111);
    assert_eq!(tables["extra"][0], json!({"a":{"blob_hex":"ff00"},"b":"Δ"}));
    let count: i64 = c
        .query_row(
            "SELECT count(*) FROM sqlite_schema WHERE type='table' AND name NOT GLOB 'sqlite_*'",
            [],
            |r| r.get(0),
        )
        .unwrap();
    assert_eq!(tables.as_object().unwrap().len(), count as usize);
    s.no_stage();
}
