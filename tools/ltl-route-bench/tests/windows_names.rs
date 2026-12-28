//! windows.h makes macros of some plain words, so C++ that compiles on Linux doesn't on Windows. Twice that was only seen on the PC.

const TAKEN: [&str; 8] = ["far", "near", "small", "hyper", "interface", "pascal", "cdecl", "ERROR"];

/// The words windows.h takes that stand in `code`, outside of its comments and texts, with their line.
fn taken(code: &str) -> Vec<(usize, String)> {
    let (mut found, mut block) = (Vec::new(), false);
    for (n, line) in code.lines().enumerate() {
        let (mut word, mut text, mut before) = (String::new(), None, ' ');
        let mut rest = line.chars().chain([' ']).peekable();
        while let Some(c) = rest.next() {
            let next = rest.peek().copied().unwrap_or(' ');
            if block {
                if c == '*' && next == '/' {
                    block = false;
                    rest.next();
                }
                continue;
            }
            if let Some(end) = text {
                if c == '\\' {
                    rest.next();
                } else if c == end {
                    text = None;
                }
                continue;
            }
            if c.is_alphanumeric() || c == '_' {
                word.push(c);
                before = c;
                continue;
            }
            if TAKEN.contains(&word.as_str()) {
                found.push((n + 1, word.clone()));
            }
            word.clear();
            match c {
                '/' if next == '/' => break,
                '/' if next == '*' => block = true,
                '"' => text = Some('"'),
                '\'' if !before.is_ascii_digit() => text = Some('\''), // (not the mark within a number: 1'000)
                _ => {}
            }
            before = c;
        }
    }
    found
}

#[test]
fn no_name_of_ours_is_one_that_windows_takes() {
    assert_eq!(taken("int near = 1; // far\nchar c = '\"'; auto s = \"small\"; /* far\nfar */ f(far); nearly(1'000, small);"), [(1, "near".into()), (3, "far".into()), (3, "small".into())]);
    let here = std::path::Path::new(env!("CARGO_MANIFEST_DIR"));
    let mut seen = 0;
    for file in std::fs::read_dir(here).unwrap().map(|f| f.unwrap().path()) {
        let name = file.file_name().unwrap().to_string_lossy().into_owned();
        // (linux_host.cpp is never built on Windows)
        if (name.ends_with(".cpp") || name.ends_with(".hpp")) && name != "linux_host.cpp" {
            seen += 1;
            assert_eq!(taken(&std::fs::read_to_string(&file).unwrap()), [], "{name}: windows.h makes a macro of this word, so it doesn't build there: another name, please");
        }
    }
    assert!(seen > 3, "the C++ files are somewhere else now");
}
