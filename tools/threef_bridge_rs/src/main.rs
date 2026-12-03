use std::env;
use std::fs::{self, OpenOptions};
use std::io::{BufRead, BufReader, Write};
use std::path::{Path, PathBuf};
use std::process;

fn json_escape(s: &str) -> String {
    let mut out = String::with_capacity(s.len() + 8);
    out.push('"');
    for ch in s.chars() {
        match ch {
            '"' => out.push_str("\\\""),
            '\\' => out.push_str("\\\\"),
            '\n' => out.push_str("\\n"),
            '\r' => out.push_str("\\r"),
            '\t' => out.push_str("\\t"),
            c if (c as u32) < 0x20 => {
                out.push_str(&format!("\\u{:04x}", c as u32));
            }
            c => out.push(c),
        }
    }
    out.push('"');
    out
}

fn token_path() -> PathBuf {
    if let Ok(p) = env::var("ONLYCHAT_3F_TOKEN_PATH") {
        if !p.trim().is_empty() {
            return PathBuf::from(p);
        }
    }
    let local = env::var("LOCALAPPDATA").unwrap_or_else(|_| ".".to_string());
    PathBuf::from(local)
        .join("3F")
        .join("Integrations")
        .join("OnlyChat.token")
}

fn pipe_request(operation: &str, fields: &[(&str, &str)]) -> Result<String, String> {
    let tok_file = token_path();
    let token = fs::read_to_string(&tok_file)
        .map_err(|e| format!("Failed to read 3F token ({}): {e}", tok_file.display()))?;
    let token = token.trim();
    if token.is_empty() {
        return Err("3F bridge token is empty.".to_string());
    }

    let mut json = format!(
        "{{\"version\":1,\"token\":{},\"operation\":{}",
        json_escape(token),
        json_escape(operation)
    );
    for (k, v) in fields {
        json.push(',');
        json.push_str(&json_escape(k));
        json.push(':');
        json.push_str(&json_escape(v));
    }
    json.push_str("}\n");

    let pipe_path = r"\\.\pipe\3F.Browser.OnlyChat.v1";
    let mut pipe = OpenOptions::new()
        .read(true)
        .write(true)
        .open(pipe_path)
        .map_err(|e| format!("Failed to connect to 3F named pipe ({pipe_path}): {e}"))?;

    pipe.write_all(json.as_bytes())
        .map_err(|e| format!("Failed to write pipe request: {e}"))?;
    pipe.flush()
        .map_err(|e| format!("Failed to flush pipe request: {e}"))?;

    let mut reader = BufReader::new(pipe);
    let mut line = String::new();
    reader
        .read_line(&mut line)
        .map_err(|e| format!("Failed to read pipe response: {e}"))?;
    Ok(line.trim_end_matches(&['\r', '\n'][..]).to_string())
}

fn cmd_read_file(path: &str) -> Result<String, String> {
    fs::read_to_string(path).map_err(|e| format!("read-file failed ({path}): {e}"))
}

fn cmd_write_file(path: &str, content: &str) -> Result<String, String> {
    let target = Path::new(path);
    if let Some(parent) = target.parent() {
        if !parent.as_os_str().is_empty() {
            fs::create_dir_all(parent)
                .map_err(|e| format!("create_dir_all failed ({}): {e}", parent.display()))?;
        }
    }
    let tmp = target.with_extension(format!(
        "{}.tmp-{}",
        target
            .extension()
            .and_then(|s| s.to_str())
            .unwrap_or("part"),
        process::id()
    ));
    fs::write(&tmp, content.as_bytes())
        .map_err(|e| format!("write temp failed ({}): {e}", tmp.display()))?;
    if target.exists() {
        let _ = fs::remove_file(target);
    }
    fs::rename(&tmp, target)
        .map_err(|e| format!("rename failed ({} -> {}): {e}", tmp.display(), target.display()))?;
    Ok(format!(
        "{{\"ok\":true,\"path\":{},\"bytes\":{}}}",
        json_escape(path),
        content.len()
    ))
}

fn scan_dir(dir: &Path, total_bytes: &mut u64, file_count: &mut u64, exes: &mut Vec<String>, vdfs: &mut Vec<String>) {
    let Ok(entries) = fs::read_dir(dir) else { return };
    for entry in entries.flatten() {
        let p = entry.path();
        if p.is_dir() {
            scan_dir(&p, total_bytes, file_count, exes, vdfs);
        } else if let Ok(meta) = entry.metadata() {
            *total_bytes += meta.len();
            *file_count += 1;
            if let Some(ext) = p.extension().and_then(|s| s.to_str()) {
                let lower = ext.to_ascii_lowercase();
                if lower == "exe" && exes.len() < 16 {
                    exes.push(p.display().to_string());
                } else if lower == "vdf" && vdfs.len() < 16 {
                    vdfs.push(p.display().to_string());
                }
            }
        }
    }
}

fn find_steamcmd() -> Option<String> {
    let candidates = [
        r"C:\steamcmd\steamcmd.exe",
        r"C:\Program Files (x86)\Steam\steamcmd\steamcmd.exe",
        r"C:\Tools\steamcmd\steamcmd.exe",
    ];
    for c in candidates {
        if Path::new(c).exists() {
            return Some(c.to_string());
        }
    }
    if let Ok(path_env) = env::var("PATH") {
        for dir in env::split_paths(&path_env) {
            let p = dir.join("steamcmd.exe");
            if p.exists() {
                return Some(p.display().to_string());
            }
        }
    }
    None
}

fn cmd_steam_check(build_dir: &str) -> Result<String, String> {
    let root = Path::new(build_dir);
    if !root.is_dir() {
        return Err(format!("Build directory does not exist: {build_dir}"));
    }
    let mut total_bytes = 0u64;
    let mut file_count = 0u64;
    let mut exes = Vec::new();
    let mut vdfs = Vec::new();
    scan_dir(root, &mut total_bytes, &mut file_count, &mut exes, &mut vdfs);
    let steamcmd = find_steamcmd();

    let exe_json = exes.iter().map(|s| json_escape(s)).collect::<Vec<_>>().join(",");
    let vdf_json = vdfs.iter().map(|s| json_escape(s)).collect::<Vec<_>>().join(",");
    let steamcmd_json = steamcmd
        .as_deref()
        .map(json_escape)
        .unwrap_or_else(|| "null".to_string());

    Ok(format!(
        "{{\"ok\":true,\"buildDir\":{},\"fileCount\":{},\"totalBytes\":{},\"executables\":[{}],\"vdfFiles\":[{}],\"steamcmd\":{}}}",
        json_escape(build_dir),
        file_count,
        total_bytes,
        exe_json,
        vdf_json,
        steamcmd_json
    ))
}

fn cmd_steam_vdf(app_id: &str, depot_id: &str, content_root: &str, out_dir: &str, desc: &str) -> Result<String, String> {
    if !app_id.chars().all(|c| c.is_ascii_digit()) || app_id.is_empty() {
        return Err("app_id must be numeric.".to_string());
    }
    if !depot_id.chars().all(|c| c.is_ascii_digit()) || depot_id.is_empty() {
        return Err("depot_id must be numeric.".to_string());
    }
    let out = Path::new(out_dir);
    fs::create_dir_all(out).map_err(|e| format!("Failed to create output dir: {e}"))?;

    let depot_path = out.join(format!("depot_build_{depot_id}.vdf"));
    let app_path = out.join(format!("app_build_{app_id}.vdf"));
    let depot_content = format!(
        "\"DepotBuildConfig\"\n{{\n  \"DepotID\" \"{depot_id}\"\n  \"ContentRoot\" \"{content_root}\"\n  \"FileMapping\"\n  {{\n    \"LocalPath\" \"*\"\n    \"DepotPath\" \".\"\n    \"recursive\" \"1\"\n  }}\n  \"FileExclusion\" \"*.pdb\"\n}}\n"
    );
    let app_content = format!(
        "\"AppBuild\"\n{{\n  \"AppID\" \"{app_id}\"\n  \"Desc\" \"{desc}\"\n  \"BuildOutput\" \"./output\"\n  \"ContentRoot\" \"{content_root}\"\n  \"Depots\"\n  {{\n    \"{depot_id}\" \"{}\"\n  }}\n}}\n",
        depot_path.display()
    );

    cmd_write_file(&depot_path.to_string_lossy(), &depot_content)?;
    cmd_write_file(&app_path.to_string_lossy(), &app_content)?;

    Ok(format!(
        "{{\"ok\":true,\"appVdf\":{},\"depotVdf\":{}}}",
        json_escape(&app_path.to_string_lossy()),
        json_escape(&depot_path.to_string_lossy())
    ))
}

fn print_usage() {
    eprintln!("threef_bridge (Rust) - 3F Browser Full-Access & Steam Release Helper");
    eprintln!("Commands:");
    eprintln!("  status");
    eprintln!("  navigate <url> [tabId]");
    eprintln!("  aria [tabId]");
    eprintln!("  read-page [tabId]");
    eprintln!("  act <action> [tabId]");
    eprintln!("  close [tabId]");
    eprintln!("  read-file <path>");
    eprintln!("  write-file <path> <content>");
    eprintln!("  steam-check <build_dir>");
    eprintln!("  steam-vdf <app_id> <depot_id> <content_root> <out_dir> [desc]");
}

fn main() {
    let args: Vec<String> = env::args().skip(1).collect();
    if args.is_empty() {
        print_usage();
        process::exit(2);
    }

    let res = match args[0].as_str() {
        "status" => pipe_request("status", &[]),
        "navigate" => {
            if args.len() < 2 { Err("Usage: navigate <url> [tabId]".into()) }
            else if args.len() >= 3 { pipe_request("navigate", &[("url", &args[1]), ("tabId", &args[2])]) }
            else { pipe_request("navigate", &[("url", &args[1])]) }
        }
        "aria" => {
            if args.len() >= 2 { pipe_request("aria", &[("tabId", &args[1])]) }
            else { pipe_request("aria", &[]) }
        }
        "read-page" => {
            if args.len() >= 2 { pipe_request("read", &[("tabId", &args[1])]) }
            else { pipe_request("read", &[]) }
        }
        "act" => {
            if args.len() < 2 { Err("Usage: act <action> [tabId]".into()) }
            else if args.len() >= 3 { pipe_request("act", &[("action", &args[1]), ("tabId", &args[2])]) }
            else { pipe_request("act", &[("action", &args[1])]) }
        }
        "close" => {
            if args.len() >= 2 { pipe_request("close", &[("tabId", &args[1])]) }
            else { pipe_request("close", &[]) }
        }
        "read-file" => {
            if args.len() < 2 { Err("Usage: read-file <path>".into()) }
            else { cmd_read_file(&args[1]) }
        }
        "write-file" => {
            if args.len() < 3 { Err("Usage: write-file <path> <content>".into()) }
            else { cmd_write_file(&args[1], &args[2]) }
        }
        "steam-check" => {
            if args.len() < 2 { Err("Usage: steam-check <build_dir>".into()) }
            else { cmd_steam_check(&args[1]) }
        }
        "steam-vdf" => {
            if args.len() < 5 { Err("Usage: steam-vdf <app_id> <depot_id> <content_root> <out_dir> [desc]".into()) }
            else {
                let desc = args.get(5).map(|s| s.as_str()).unwrap_or("3F Steam Build");
                cmd_steam_vdf(&args[1], &args[2], &args[3], &args[4], desc)
            }
        }
        other => Err(format!("Unknown command: {other}")),
    };

    match res {
        Ok(out) => println!("{out}"),
        Err(err) => {
            eprintln!("{{\"ok\":false,\"error\":{}}}", json_escape(&err));
            process::exit(1);
        }
    }
}
