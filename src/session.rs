//! File-scoped local worker. One pipe, bounded frames and no socket, shared
//! server or implicit retry. The public assistant pipe never accepts desktop
//! commands, alternate file paths, or snapshot operations.
use crate::{Result, assistant, db, dispatch};
use serde_json::{Value, json};
#[cfg(test)]
mod tests;
use std::io::{BufRead, Read, Write};

fn run(path: &str, desktop: bool, line: &str) -> Result<Value> {
    if desktop {
        if let Some(text) = line.strip_prefix("D ") {
            let request: Value = serde_json::from_str(text)?;
            // A projection is independent of the open file and needs no SQLite connection.
            if request["command"] == "card_paydown" {
                return Ok(serde_json::to_value(crate::card_paydown::calculate(
                    serde_json::from_value(request["terms"].clone())?,
                )?)?);
            }
            if request["command"] == "create_file" {
                let code = crate::get_str(&request, "currency")?;
                let formats = serde_json::from_value(request["formats"].clone())?;
                let file = crate::open_file_with_formats(path, Some(code), formats)?;
                return Ok(json!(crate::currency::code(&file)?));
            }
            return dispatch(&mut db(path)?, request);
        }
        assistant::request(path, line.strip_prefix("A ").ok_or("Unknown request type")?)
    } else {
        assistant::request(path, line)
    }
}

// This connection only observes external commits. No writer or snapshot
// remains open between requests. Every command, including a desktop write,
// uses a different connection, so SQLite advances this observer's data_version.
#[derive(Default)]
struct Views {
    observer: Option<rusqlite::Connection>,
    epoch: Option<i64>,
    rows: std::collections::VecDeque<(String, Vec<u8>)>,
    size: usize,
    #[cfg(test)]
    hits: usize,
}
impl Views {
    fn version(&mut self, path: &str) -> Result<i64> {
        if self.observer.is_none() {
            self.observer = Some(assistant::open_existing(
                path,
                rusqlite::OpenFlags::SQLITE_OPEN_READ_ONLY,
            )?);
        }
        Ok(self
            .observer
            .as_ref()
            .unwrap()
            .query_row("PRAGMA data_version", [], |r| r.get(0))?)
    }
    fn reusable(desktop: bool, line: &str) -> bool {
        if line.len() > 16384 {
            return false;
        }
        if !desktop {
            return assistant::reusable(line);
        }
        if let Some(input) = line.strip_prefix("A ") {
            return assistant::reusable(input);
        }
        let Some(text) = line.strip_prefix("D ") else {
            return false;
        };
        let Ok(v) = serde_json::from_str::<Value>(text) else {
            return false;
        };
        matches!(
            v["command"].as_str(),
            Some(
                "worth_history"
                    | "register"
                    | "bills"
                    | "cash_project"
                    | "income_outlook"
                    | "scenarios"
                    | "categories"
                    | "accounts"
                    | "budget_workspace"
                    | "next_payday"
            )
        )
    }
    fn respond(&mut self, path: &str, desktop: bool, line: &str) -> Result<Vec<u8>> {
        let mut reuse = false;
        if Self::reusable(desktop, line) {
            let version = self.version(path).ok();
            if version.is_none() || version != self.epoch {
                self.rows.clear();
                self.size = 0;
                self.epoch = version;
                if version.is_none() {
                    self.observer = None;
                }
            }
            reuse = version.is_some();
            if let Some(index) = self.rows.iter().position(|(key, _)| key == line) {
                let pair = self.rows.remove(index).unwrap();
                let response = pair.1.clone();
                self.rows.push_front(pair);
                #[cfg(test)]
                {
                    self.hits += 1;
                }
                return Ok(response);
            }
        }
        let data = run(path, desktop, line)?;
        let reply = serde_json::to_vec(&json!({"version":1,"ok":true,"data":data}))?;
        if reuse && reply.len() <= 1024 * 1024 {
            self.size += reply.len() + line.len();
            self.rows.push_front((line.into(), reply.clone()));
            while self.rows.len() > 48 || self.size > 6 * 1024 * 1024 {
                let (k, v) = self.rows.pop_back().unwrap();
                self.size -= k.len() + v.len();
            }
        }
        Ok(reply)
    }
}

pub fn serve(
    path: String,
    desktop: bool,
    mut input: impl BufRead,
    mut output: impl Write,
) -> std::io::Result<()> {
    let limit = if desktop {
        64 * 1024 * 1024
    } else {
        4 * 1024 * 1024
    };
    let mut bytes = Vec::new();
    let mut views = Views::default();
    let _forecasts = crate::daily::Session::start();
    loop {
        bytes.clear();
        if input
            .by_ref()
            .take(limit + 2)
            .read_until(b'\n', &mut bytes)?
            == 0
        {
            break;
        }
        // A broken or oversized frame must never execute a partial write.
        if bytes.last() != Some(&b'\n') {
            writeln!(
                output,
                "{}",
                json!({"version":1,"ok":false,"error":"Incomplete or oversized frame."})
            )?;
            output.flush()?;
            break;
        }
        bytes.pop();
        if bytes.last() == Some(&b'\r') {
            bytes.pop();
        }
        let result = std::str::from_utf8(&bytes)
            .map_err(Into::into)
            .and_then(|line| views.respond(&path, desktop, line));
        match result {
            Ok(reply) => output.write_all(&reply)?,
            Err(error) => serde_json::to_writer(
                &mut output,
                &json!({"version":1,"ok":false,"error":error.to_string()}),
            )?,
        }
        output.write_all(b"\n")?;
        output.flush()?;
    }
    Ok(())
}
