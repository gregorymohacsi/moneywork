//! Portable logical export from one validated backup image, including extension tables.
use super::*;
use rusqlite::types::ValueRef;

pub(super) fn document(image: &[u8]) -> Result<Vec<u8>> {
    let mut c = Connection::open_in_memory()?;
    let data = &image[HEADER..image.len() - DIGEST];
    c.deserialize_read_exact(MAIN_DB, data, data.len(), true)?;
    c.execute_batch("PRAGMA trusted_schema=OFF; PRAGMA query_only=ON;")?;
    let mut tables = c.prepare("SELECT name FROM sqlite_schema WHERE type='table' AND name NOT GLOB 'sqlite_*' ORDER BY name")?;
    let mut out = Vec::new();
    write!(
        &mut out,
        "{{\"format\":\"moneywork-ledger-v1\",\"currency\":{},\"schema\":{},\"tables\":{{",
        serde_json::to_string(&crate::currency::code(&c)?)?,
        crate::currency::version(&c)?
    )?;
    for (i, name) in tables
        .query_map([], |row| row.get::<_, String>(0))?
        .enumerate()
    {
        let name = name?;
        if i > 0 {
            out.push(b',');
        }
        serde_json::to_writer(&mut out, &name)?;
        out.extend_from_slice(b":[\n");
        let mut q = c.prepare(&format!("SELECT * FROM \"{}\"", name.replace('"', "\"\"")))?;
        let columns: Vec<String> = q.column_names().into_iter().map(String::from).collect();
        let mut rows = q.query([])?;
        let mut first = true;
        while let Some(row) = rows.next()? {
            if !first {
                out.extend_from_slice(b",\n");
            }
            first = false;
            let mut object = serde_json::Map::new();
            for (col, key) in columns.iter().enumerate() {
                let value = match row.get_ref(col)? {
                    ValueRef::Null => Value::Null,
                    ValueRef::Integer(n) => json!(n),
                    ValueRef::Real(n) if n.is_finite() => json!(n),
                    ValueRef::Real(_) => return Err("Non-finite number in export.".into()),
                    ValueRef::Text(s) => json!(std::str::from_utf8(s)?),
                    ValueRef::Blob(b) => {
                        json!({"blob_hex":b.iter().map(|v| format!("{v:02x}")).collect::<String>()})
                    }
                };
                object.insert(key.clone(), value);
            }
            serde_json::to_writer(&mut out, &object)?;
            if out.len() > 512 * 1024 * 1024 {
                return Err("JSON export exceeds 512 MiB.".into());
            }
        }
        out.push(b']');
    }
    out.extend_from_slice(b"}}\n");
    Ok(out)
}
