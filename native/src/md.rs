//! Разбор Markdown в ответах ИИ. Ответ приходит потоком и перерисовывается много раз в секунду, поэтому разбор идёт за один проход и терпит недописанное.
//! Наружу — тот же текст с метками: \x1E вид \x1F содержимое — блок; \x02 буква — начало и конец начертания.
//! Начертания: b жирный, i курсив, s зачёркнутый, u подчёркнутый, h выделенный, c код, k клавиша, ^ и _ — индексы, p скрытый, m формула, l ссылка (адрес \x03 подпись), g картинка (адрес \x03 подпись), f сноска.
//! Блоки: p абзац, h1–h6, l n o x — пункты списков, a — продолжение пункта, q цитата, Q цитата с содержимым, N выноска, D раскрывающийся блок (в этих трёх внутри снова Markdown), c код, T t таблица, r черта, m формула, d определение, f сноска.

use std::collections::HashMap;
use std::cell::Cell;

fn is_rule(s: &str) -> bool {
    let t: String = s.chars().filter(|c| !c.is_whitespace()).collect();
    t.len() >= 3 && (t.chars().all(|c| c == '-') || t.chars().all(|c| c == '*') || t.chars().all(|c| c == '_'))
}
fn is_table_rule(s: &str) -> bool { s.contains('-') && s.contains('|') && s.chars().all(|c| matches!(c, '|' | '-' | ':' | ' ' | '\t')) }

const TAGS: [(&str, &str); 17] = [("b", "b"), ("strong", "b"), ("i", "i"), ("em", "i"), ("s", "s"), ("del", "s"), ("strike", "s"), ("u", "u"), ("ins", "u"), ("mark", "h"), ("code", "c"), ("tt", "c"), ("kbd", "k"), ("sup", "^"), ("sub", "_"), ("tg-spoiler", "p"), ("spoiler", "p")];
const NAMES: [(&str, &str); 26] = [("amp", "&"), ("lt", "<"), ("gt", ">"), ("quot", "\""), ("apos", "'"), ("nbsp", "\u{a0}"), ("mdash", "—"), ("ndash", "–"), ("hellip", "…"), ("laquo", "«"), ("raquo", "»"), ("copy", "©"), ("reg", "®"), ("trade", "™"), ("times", "×"), ("deg", "°"), ("plusmn", "±"), ("rarr", "→"), ("larr", "←"), ("uarr", "↑"), ("darr", "↓"), ("bull", "•"), ("middot", "·"), ("euro", "€"), ("ne", "≠"), ("infin", "∞")];
const FACES: [(&str, &str); 60] = [("smile", "😄"), ("grin", "😁"), ("joy", "😂"), ("wink", "😉"), ("blush", "😊"), ("heart_eyes", "😍"), ("thinking", "🤔"), ("sob", "😭"), ("cry", "😢"), ("scream", "😱"), ("sunglasses", "😎"), ("tada", "🎉"), ("fire", "🔥"), ("rocket", "🚀"), ("star", "⭐"), ("sparkles", "✨"), ("heart", "❤️"), ("broken_heart", "💔"), ("thumbsup", "👍"), ("+1", "👍"), ("thumbsdown", "👎"), ("-1", "👎"), ("clap", "👏"), ("pray", "🙏"), ("muscle", "💪"), ("wave", "👋"), ("ok_hand", "👌"), ("eyes", "👀"), ("brain", "🧠"), ("bulb", "💡"), ("warning", "⚠️"), ("x", "❌"), ("white_check_mark", "✅"), ("heavy_check_mark", "✔️"), ("question", "❓"), ("exclamation", "❗"), ("information_source", "ℹ️"), ("no_entry", "⛔"), ("lock", "🔒"), ("key", "🔑"), ("mag", "🔍"), ("memo", "📝"), ("book", "📖"), ("books", "📚"), ("computer", "💻"), ("phone", "📱"), ("email", "📧"), ("calendar", "📅"), ("clock", "🕐"), ("hourglass", "⌛"), ("chart_with_upwards_trend", "📈"), ("bar_chart", "📊"), ("gear", "⚙️"), ("wrench", "🔧"), ("hammer", "🔨"), ("bug", "🐛"), ("package", "📦"), ("point_right", "👉"), ("100", "💯"), ("coffee", "☕")];

/// Что известно о документе целиком: адреса ссылок [текст][имя]. deep бережёт от вложенности, на которой кончится стек.
struct Doc { refs: HashMap<String, String>, deep: Cell<u32> }

impl Doc {
    fn put(&self, mark: char, s: &[char], out: &mut String) { out.push('\x02'); out.push(mark); self.inline(s, out); out.push('\x02'); out.push(mark); }

    /// Начертания внутри строки.
    fn inline(&self, c: &[char], out: &mut String) {
        if self.deep.get() > 24 { out.extend(c); return; }
        self.deep.set(self.deep.get() + 1);
        self.walk(c, out);
        self.deep.set(self.deep.get() - 1);
    }

    fn walk(&self, c: &[char], out: &mut String) {
        let find = |from: usize, mark: &[char]| (from..(c.len() + 1).saturating_sub(mark.len())).find(|&i| c[i..i + mark.len()] == *mark && c[i - 1] != '\\');
        let word = |i: usize| c.get(i).is_some_and(|x| x.is_alphanumeric());
        // парная метка из одинаковых знаков: ==так==
        let pair = |i: usize, n: usize| { let m = vec![c[i]; n]; (c.len() > i + n && c[i..].starts_with(&m) && !c[i + n].is_whitespace()).then(|| find(i + n, &m).filter(|&e| e > i + n && !c[e - 1].is_whitespace())).flatten() };
        let raw = |mark: char, s: &[char], out: &mut String| { out.push('\x02'); out.push(mark); out.extend(s); out.push('\x02'); out.push(mark); };
        let mut i = 0;
        while i < c.len() {
            let two = c.get(i + 1).copied().unwrap_or(' ');
            match c[i] {
                '\\' if two == '(' => match find(i + 2, &['\\', ')']) { Some(e) if e > i + 2 => { raw('m', &c[i + 2..e], out); i = e + 2; } _ => { out.push('('); i += 2; } },
                '\\' if two == '\n' => { out.push('\n'); i += 2; }
                '\\' if two.is_ascii_punctuation() => { out.push(two); i += 2; }
                '$' if !two.is_whitespace() && two != '$' && !(i > 0 && word(i - 1)) => {
                    // «от $5 до $10» — деньги, а не формула: закрывающий знак не может стоять после пробела или перед цифрой
                    match (i + 2..c.len()).find(|&k| c[k] == '$' && c[k - 1] != '\\').filter(|&k| !c[k - 1].is_whitespace() && !c.get(k + 1).is_some_and(|x| x.is_alphanumeric()) && !c[i..k].contains(&'\n')) {
                        Some(e) => { raw('m', &c[i + 1..e], out); i = e + 1; }
                        None => { out.push('$'); i += 1; }
                    }
                }
                '$' if two == '$' => match find(i + 2, &['$', '$']) { Some(e) if e > i + 2 => { raw('m', &c[i + 2..e], out); i = e + 2; } _ => { out.push_str("$$"); i += 2; } },
                '`' => {
                    let n = c[i..].iter().take_while(|x| **x == '`').count();
                    let end = (i + n..c.len()).find(|&k| c[k] == '`' && c[k - 1] != '`' && c[k..].iter().take_while(|x| **x == '`').count() == n);
                    if let Some(e) = end.filter(|e| *e > i + n) {
                        let mut s = &c[i + n..e];
                        if s.len() > 2 && s[0] == ' ' && s[s.len() - 1] == ' ' && s.iter().any(|x| *x != ' ') { s = &s[1..s.len() - 1]; }
                        raw('c', s, out); i = e + n;
                    } else { out.extend(&c[i..i + n]); i += n; }
                }
                '*' | '_' if two == c[i] && c.get(i + 2) == Some(&c[i]) && pair(i, 3).is_some() => { let e = pair(i, 3).unwrap(); out.push_str("\x02b"); self.put('i', &c[i + 3..e], out); out.push_str("\x02b"); i = e + 3; }
                '*' | '_' if two == c[i] => {
                    let m = [c[i], c[i]];
                    // **жирный с *курсивом*** — закрывают последние две звёздочки
                    match find(i + 2, &m).filter(|e| *e > i + 2 && !c[i + 2].is_whitespace()).map(|e| if c.get(e + 2) == Some(&c[i]) && c[i + 2..e].iter().filter(|x| **x == c[i]).count() % 2 == 1 { e + 1 } else { e }) {
                        Some(e) => { self.put('b', &c[i + 2..e], out); i = e + 2; }
                        None => { out.push(c[i]); out.push(c[i]); i += 2; }
                    }
                }
                '*' | '_' => {
                    let m = c[i];
                    // snake_case и 2*3 — не курсив
                    let left = i == 0 || !c[i - 1].is_alphanumeric();
                    let mut k = i + 1; let mut end = None;
                    if left && !two.is_whitespace() {
                        while k < c.len() {
                            // внутри может быть жирный: его звёздочки — не конец курсива
                            if c[k] == m && c.get(k + 1) == Some(&m) { let n = c[k..].iter().take_while(|x| **x == m).count(); if n == 3 { k += 2; } else { k += n; continue; } }
                            if c[k] == m && k > i + 1 && !c[k - 1].is_whitespace() && !word(k + 1) { end = Some(k); break; }
                            k += 1;
                        }
                    }
                    match end { Some(e) => { self.put('i', &c[i + 1..e], out); i = e + 1; } None => { out.push(m); i += 1; } }
                }
                '~' if two == '~' => match pair(i, 2) { Some(e) => { self.put('s', &c[i + 2..e], out); i = e + 2; } None => { out.push_str("~~"); i += 2; } },
                // H~2~O — индекс, ~слово~ отдельно — зачёркнутое
                '~' => match pair(i, 1).filter(|&e| !c[i..e].contains(&'\n')) { Some(e) => { self.put(if i > 0 && word(i - 1) && !c[i..e].contains(&' ') { '_' } else if word(i.wrapping_sub(1)) || word(e + 1) { out.push('~'); i += 1; continue } else { 's' }, &c[i + 1..e], out); i = e + 1; } None => { out.push('~'); i += 1; } },
                '^' if i > 0 && !c[i - 1].is_whitespace() => match pair(i, 1).filter(|&e| !c[i..e].contains(&' ')) { Some(e) => { self.put('^', &c[i + 1..e], out); i = e + 1; } None => { out.push('^'); i += 1; } },
                '=' if two == '=' && !(i > 0 && word(i - 1)) => match pair(i, 2).filter(|&e| c.get(e + 2) != Some(&'=')) { Some(e) => { self.put('h', &c[i + 2..e], out); i = e + 2; } None => { out.push_str("=="); i += 2; } },
                '+' if two == '+' && !(i > 0 && word(i - 1)) => match pair(i, 2) { Some(e) => { self.put('u', &c[i + 2..e], out); i = e + 2; } None => { out.push_str("++"); i += 2; } },
                '|' if two == '|' => match pair(i, 2) { Some(e) => { self.put('p', &c[i + 2..e], out); i = e + 2; } None => { out.push_str("||"); i += 2; } },
                '!' if two == '[' => match self.link(c, i + 1) { Some((a, b, url, e)) => { out.push_str("\x02g"); out.push_str(&url); out.push('\x03'); out.extend(&c[a..b]); out.push_str("\x02g"); i = e; } None => { out.push('!'); i += 1; } },
                '[' if two == '^' => match (i + 2..c.len()).find(|&k| c[k] == ']').filter(|&e| e > i + 2 && e < i + 40 && !c[i..e].contains(&' ')) { Some(e) => { raw('f', &c[i + 2..e], out); i = e + 1; } None => { out.push('['); i += 1; } },
                '[' => match self.link(c, i) { Some((a, b, url, e)) => { out.push_str("\x02l"); out.push_str(&url); out.push('\x03'); self.inline(&c[a..b], out); out.push_str("\x02l"); i = e; } None => { out.push('['); i += 1; } },
                '&' => {
                    let e = (i + 1..c.len().min(i + 12)).find(|&k| c[k] == ';');
                    let sign = e.and_then(|e| { let n: String = c[i + 1..e].iter().collect(); if let Some(d) = n.strip_prefix('#') { let v = if let Some(x) = d.strip_prefix(['x', 'X']) { u32::from_str_radix(x, 16).ok() } else { d.parse().ok() }; v.and_then(char::from_u32).filter(|x| !x.is_control()).map(String::from) } else { NAMES.iter().find(|x| x.0 == n).map(|x| x.1.to_string()) } });
                    match sign { Some(s) => { out.push_str(&s); i = e.unwrap() + 1; } None => { out.push('&'); i += 1; } }
                }
                ':' if !(i > 0 && word(i - 1)) => {
                    let e = (i + 2..c.len().min(i + 28)).find(|&k| c[k] == ':');
                    let face = e.and_then(|e| { let n: String = c[i + 1..e].iter().collect(); FACES.iter().find(|x| x.0 == n) });
                    match face { Some(f) => { out.push_str(f.1); i = e.unwrap() + 1; } None => { out.push(':'); i += 1; } }
                }
                '<' => i = self.tag(c, i, out),
                'h' | 'w' if !(i > 0 && word(i - 1)) && (c[i..].starts_with(&['h', 't', 't', 'p']) || c[i..].starts_with(&['w', 'w', 'w', '.'])) => {
                    let mut e = i;
                    while e < c.len() && !c[e].is_whitespace() && !matches!(c[e], '<' | '>' | '"' | '«' | '»' | '`' | '|') { e += 1; }
                    while e > i && (matches!(c[e - 1], '.' | ',' | ';' | ':' | '!' | '?' | '*' | '_' | '~') || c[e - 1] == ')' && c[i..e].iter().filter(|x| **x == ')').count() > c[i..e].iter().filter(|x| **x == '(').count()) { e -= 1; }
                    let u: String = c[i..e].iter().collect();
                    let to = if u.starts_with("http://") || u.starts_with("https://") { u.clone() } else if u.starts_with("www.") && u.len() > 6 && u[4..].contains('.') { format!("https://{u}") } else { String::new() };
                    if to.is_empty() { out.push(c[i]); i += 1; } else { out.push_str("\x02l"); out.push_str(&to); out.push('\x03'); out.push_str(&u); out.push_str("\x02l"); i = e; }
                }
                x => { out.push(x); i += 1; }
            }
        }
    }

    /// Ссылка с позиции '[': подпись, адрес, где кончается. Понимает (адрес "название"), <адрес с пробелом> и [имя].
    fn link(&self, c: &[char], at: usize) -> Option<(usize, usize, String, usize)> {
        let mut depth = 0;
        let close = (at..c.len()).find(|&k| { let esc = k > 0 && c[k - 1] == '\\'; if c[k] == '[' && !esc { depth += 1; } else if c[k] == ']' && !esc { depth -= 1; } depth == 0 })?;
        match c.get(close + 1) {
            Some('(') => {
                let mut depth = 0;
                let end = (close + 1..c.len()).find(|&e| { if c[e] == '(' { depth += 1; } else if c[e] == ')' { depth -= 1; } depth == 0 })?;
                let s: String = c[close + 2..end].iter().collect(); let s = s.trim();
                let url = if let Some(r) = s.strip_prefix('<') { r.split('>').next().unwrap_or("") } else { s.split([' ', '\n']).next().unwrap_or("") };
                Some((at + 1, close, url.to_string(), end + 1))
            }
            Some('[') => {
                let end = (close + 2..c.len()).find(|&k| c[k] == ']')?;
                let name: String = if end == close + 2 { &c[at + 1..close] } else { &c[close + 2..end] }.iter().collect();
                self.refs.get(&name.trim().to_lowercase()).map(|u| (at + 1, close, u.clone(), end + 1))
            }
            _ => { let name: String = c[at + 1..close].iter().collect(); self.refs.get(&name.trim().to_lowercase()).map(|u| (at + 1, close, u.clone(), close + 1)) }
        }
    }

    /// Знакомый тег превращаем в начертание, адрес в <…> — в ссылку. Остальное показываем как есть: в ответе про HTML это и есть текст.
    fn tag(&self, c: &[char], i: usize, out: &mut String) -> usize {
        let Some(e) = (i + 1..c.len().min(i + 600)).find(|&k| c[k] == '>') else { out.push('<'); return i + 1 };
        let body: String = c[i + 1..e].iter().collect(); let low = body.trim_end_matches('/').trim().to_lowercase();
        if low == "br" || low == "wbr" { if low == "br" { out.push('\n'); } return e + 1; }
        if body.starts_with("http://") || body.starts_with("https://") { out.push_str(&format!("\x02l{body}\x03{body}\x02l")); return e + 1; }
        if body.starts_with("!--") { return (i + 4..c.len().saturating_sub(2)).find(|&k| c[k..].starts_with(&['-', '-', '>'])).map_or(c.len(), |k| k + 3); }
        let name = low.split_whitespace().next().unwrap_or("").to_string();
        let end = |from: usize| { let m: Vec<char> = format!("</{name}>").chars().collect(); (from..(c.len() + 1).saturating_sub(m.len())).find(|&k| c[k] == '<' && c[k..k + m.len()].iter().zip(&m).all(|(a, b)| a.to_ascii_lowercase() == *b)).map(|k| (k, k + m.len())) };
        let attr = |key: &str| body.find(&format!("{key}=")).map(|p| { let r = &body[p + key.len() + 1..]; let q = r.chars().next().unwrap_or(' '); if q == '"' || q == '\'' { r[1..].split(q).next().unwrap_or("").to_string() } else { r.split_whitespace().next().unwrap_or("").to_string() } });
        if let Some((_, m)) = TAGS.iter().find(|t| t.0 == name) && let Some((a, b)) = end(e + 1) {
            let m = m.chars().next().unwrap();
            if m == 'c' { out.push_str("\x02c"); out.extend(&c[e + 1..a]); out.push_str("\x02c"); } else { self.put(m, &c[e + 1..a], out); }
            return b;
        }
        if name == "a" && let (Some(u), Some((a, b))) = (attr("href"), end(e + 1)) { out.push_str("\x02l"); out.push_str(&u); out.push('\x03'); self.inline(&c[e + 1..a], out); out.push_str("\x02l"); return b; }
        if name == "img" && let Some(u) = attr("src") { out.push_str(&format!("\x02g{u}\x03{}\x02g", attr("alt").unwrap_or_default())); return e + 1; }
        if matches!(name.as_str(), "span" | "font" | "small" | "big" | "center" | "div" | "p" | "/span" | "/font" | "/small" | "/big" | "/center" | "/div" | "/p") { return e + 1; }
        out.push('<'); i + 1
    }

    fn text(&self, s: &str, out: &mut String) { self.inline(&s.chars().collect::<Vec<_>>(), out); }
}

/// Пункт списка: сколько знаков занимает метка, вид и номер.
fn item(t: &str) -> Option<(usize, &'static str, &str)> {
    for m in ["- ", "* ", "+ ", "• ", "– "] { if let Some(r) = t.strip_prefix(m) { return Some(if r.starts_with("[ ] ") { (m.len() + 4, "o", "") } else if r.starts_with("[x] ") || r.starts_with("[X] ") { (m.len() + 4, "x", "") } else { (m.len(), "l", "") }); } }
    let digits = t.chars().take_while(char::is_ascii_digit).count();
    ((1..=5).contains(&digits) && (t[digits..].starts_with(". ") || t[digits..].starts_with(") "))).then(|| (digits + 2, "n", &t[..digits]))
}
fn width(line: &str) -> usize { line.chars().take_while(|c| c.is_whitespace()).map(|c| if c == '\t' { 4 } else { 1 }).sum() }
/// Убирает у строки не больше n столбцов отступа.
fn dedent(line: &str, n: usize) -> &str { let mut w = 0; for (k, c) in line.char_indices() { if w >= n || !c.is_whitespace() { return &line[k..]; } w += if c == '\t' { 4 } else { 1 }; } "" }

pub fn parse(src: &str) -> String {
    let clean: String = src.chars().filter(|c| !matches!(c, '\x01'..='\x08' | '\x1c'..='\x1f' | '\r' | '\0')).collect();
    let mut lines: Vec<&str> = clean.split('\n').collect();
    let mut doc = Doc { refs: HashMap::new(), deep: Cell::new(0) };
    // адреса ссылок внизу документа: [имя]: адрес
    let mut fenced = false;
    lines.retain(|l| {
        let t = l.trim();
        if t.starts_with("```") || t.starts_with("~~~") { fenced = !fenced; }
        if fenced || !t.starts_with('[') || t.starts_with("[^") { return true; }
        let Some((name, url)) = t[1..].split_once("]:") else { return true };
        let u = url.split_whitespace().next().unwrap_or("").trim_matches(['<', '>']);
        if !(u.starts_with("http") || u.starts_with("mailto:")) { return true; }
        doc.refs.insert(name.trim().to_lowercase(), u.to_string()); false
    });
    let mut out = String::with_capacity(clean.len() + 64);
    let open = |out: &mut String, kind: &str| { out.push('\x1e'); out.push_str(kind); out.push('\x1f'); };
    let (mut i, mut para) = (0, false);
    // отступы открытых пунктов: по ним видно, на каком уровне следующий
    let mut stack: Vec<usize> = vec![];
    while i < lines.len() {
        let line = lines[i];
        let t = line.trim_start();
        let pad = width(line);
        i += 1;
        if t.is_empty() { para = false; continue; }
        if let Some(f) = ["```", "~~~"].iter().find(|f| t.starts_with(**f)) {
            let ticks: String = t.chars().take_while(|c| f.starts_with(*c)).collect();
            // `` ```так``` `` в одну строку — это не блок
            if !t[ticks.len()..].contains('`') {
                let lang = t[ticks.len()..].split([' ', '{', ',']).next().unwrap_or("").to_lowercase();
                let from = i;
                while i < lines.len() && !(lines[i].trim().starts_with(&ticks) && lines[i].trim().trim_start_matches(|c| f.starts_with(c)).is_empty()) { i += 1; }
                open(&mut out, &if lang == "math" || lang == "latex" && !lines[from..i].iter().any(|l| l.contains("\\begin{document}")) { "m".to_string() } else { format!("c{lang}") });
                out.push_str(&lines[from..i].iter().map(|l| dedent(l, pad)).collect::<Vec<_>>().join("\n"));
                i += 1; // закрывающие кавычки; у недописанного ответа их ещё нет
                para = false;
                continue;
            }
        }
        // формула на отдельных строках
        if let Some((a, b)) = [("$$", "$$"), ("\\[", "\\]"), ("\\begin{", "\\end{")].iter().find(|m| t.starts_with(m.0)) {
            let whole = *a == "\\begin{"; let first = if whole { t } else { &t[2..] };
            let mut body = String::new(); let mut done = false; let mut l = first; let from = i;
            loop {
                if let Some(e) = l.find(b) { if whole { body.push_str(l); done = true; } else { body.push_str(&l[..e]); done = l[e + 2..].trim().trim_matches(['.', ',']).is_empty(); } break; }
                body.push_str(l); body.push('\n');
                if i >= lines.len() || i - from > 60 { break; }
                l = lines[i]; i += 1;
            }
            if done || i >= lines.len() && from < lines.len() { open(&mut out, "m"); out.push_str(body.trim()); para = false; continue; }
            i = from;
        }
        let hashes = t.chars().take_while(|c| *c == '#').count();
        if pad < 4 && (1..=6).contains(&hashes) && t[hashes..].starts_with(' ') {
            open(&mut out, &format!("h{hashes}"));
            doc.text(t[hashes..].trim().trim_end_matches('#').trim_end(), &mut out);
            para = false; stack.clear();
            continue;
        }
        // заголовок, подчёркнутый строкой === или ---
        if !para && pad < 4 && item(t).is_none() && !t.starts_with(['>', '|', '<']) && i < lines.len() && !t.contains('|') {
            let u = lines[i].trim();
            if u.len() >= 3 && (u.chars().all(|c| c == '=') || u.chars().all(|c| c == '-')) && t.chars().count() < 120 { open(&mut out, if u.starts_with('=') { "h1" } else { "h2" }); doc.text(t.trim_end(), &mut out); i += 1; stack.clear(); continue; }
        }
        if is_rule(t) { open(&mut out, "r"); para = false; stack.clear(); continue; }
        if t.contains('|') && i < lines.len() && is_table_rule(lines[i].trim()) {
            let cut = |l: &str| -> Vec<String> { let l = l.trim(); let l = l.strip_prefix('|').unwrap_or(l); let l = if l.ends_with("\\|") { l } else { l.strip_suffix('|').unwrap_or(l) }; let l = l.replace("\\|", "\x04"); let mut code = false; let mut v = vec![String::new()]; for c in l.chars() { if c == '`' { code = !code; } if c == '|' && !code { v.push(String::new()); } else { v.last_mut().unwrap().push(if c == '\x04' { '|' } else if c == '\t' { ' ' } else { c }); } } v };
            let sides: String = cut(lines[i]).iter().map(|c| { let c = c.trim(); match (c.starts_with(':'), c.ends_with(':')) { (true, true) => 'c', (_, true) => 'r', _ => 'l' } }).collect();
            let row = |l: &str, kind: &str, out: &mut String| { open(out, kind); for (k, cell) in cut(l).iter().enumerate() { if k > 0 { out.push('\t'); } let mut s = String::new(); doc.text(cell.trim(), &mut s); out.push_str(&s); } };
            row(t, &format!("T{sides}"), &mut out);
            i += 1;
            while i < lines.len() && lines[i].contains('|') && !lines[i].trim().is_empty() { row(lines[i], "t", &mut out); i += 1; }
            para = false;
            continue;
        }
        if t.starts_with('>') {
            let mut inner = vec![t[1..].strip_prefix(' ').unwrap_or(&t[1..])];
            while i < lines.len() && lines[i].trim_start().starts_with('>') { let l = &lines[i].trim_start()[1..]; inner.push(l.strip_prefix(' ').unwrap_or(l)); i += 1; }
            para = false; stack.clear();
            // > [!NOTE] — выноска, как на GitHub
            if let Some(kind) = inner[0].trim().strip_prefix("[!").and_then(|r| r.split_once(']')) && kind.0.chars().all(|c| c.is_ascii_alphabetic()) && !kind.0.is_empty() {
                open(&mut out, &format!("N{}\x03{}", kind.0.to_lowercase(), kind.1.trim_start_matches(['-', '+']).trim())); out.push_str(&inner[1..].join("\n")); continue;
            }
            let plain = !inner.iter().any(|l| { let l = l.trim_start(); l.is_empty() || l.starts_with(['>', '#', '|', '`', '~', '$']) || item(l).is_some() });
            if plain { open(&mut out, "q"); for (k, l) in inner.iter().enumerate() { if k > 0 { out.push('\n'); } doc.text(l.trim(), &mut out); } } else { open(&mut out, "Q"); out.push_str(&inner.join("\n")); }
            continue;
        }
        let low = t.to_lowercase();
        if low.starts_with("<details") {
            let from = i - 1; let mut depth = 0i32;
            loop { let l = lines[i - 1].to_lowercase(); depth += l.matches("<details").count() as i32 - l.matches("</details").count() as i32; if depth <= 0 || i >= lines.len() { break; } i += 1; }
            let mut body = lines[from..i].join("\n"); let lower = body.to_lowercase();
            // нижний регистр может изменить длину в байтах — тогда ищем в исходном тексте
            let at = |k: &str| if lower.len() == body.len() { lower.find(k) } else { body.find(k) };
            let title = at("<summary>").and_then(|a| at("</summary>").filter(|b| *b >= a + 9).map(|b| body[a + 9..b].trim().to_string())).unwrap_or_default();
            let end = body.len() - if body.trim_end().to_lowercase().ends_with("</details>") { body.len() - body.trim_end().len() + 10 } else { 0 };
            let start = at("</summary>").map(|b| b + 10).or_else(|| body.find('>').map(|b| b + 1)).unwrap_or(0).min(end);
            body = body.get(start..end).unwrap_or("").to_string();
            let mut head = String::new(); doc.text(&title, &mut head);
            open(&mut out, &format!("D{head}")); out.push_str(body.trim_matches('\n')); para = false; continue;
        }
        if low == "</details>" || low == "<div>" || low == "</div>" || low.starts_with("<div ") && low.ends_with('>') { continue; }
        if let Some((name, body)) = t.strip_prefix("[^").and_then(|r| r.split_once("]:")) && !name.is_empty() && !name.contains(' ') {
            open(&mut out, &format!("f{name}")); doc.text(body.trim(), &mut out);
            while i < lines.len() && width(lines[i]) >= 2 && !lines[i].trim().is_empty() { out.push('\n'); doc.text(lines[i].trim(), &mut out); i += 1; }
            para = false; continue;
        }
        if let Some((n, kind, num)) = item(t) {
            while stack.last().is_some_and(|&p| pad < p) { stack.pop(); }
            if stack.last().is_none_or(|&p| pad >= p + 2) { stack.push(pad); }
            let level = (stack.len() - 1).min(8);
            open(&mut out, &if kind == "n" { format!("n{level}.{num}") } else { format!("{kind}{level}") });
            doc.text(t[n..].trim(), &mut out);
            para = true;
            continue;
        }
        // «Слово» и следующая строка «: объяснение»
        if !para && i < lines.len() && lines[i].starts_with(": ") {
            open(&mut out, "d"); doc.text(t.trim_end(), &mut out); out.push('\x04');
            let mut first = true;
            while i < lines.len() && lines[i].starts_with(": ") { if !first { out.push('\n'); } first = false; doc.text(lines[i][2..].trim(), &mut out); i += 1; }
            continue;
        }
        if !stack.is_empty() && !para { while stack.len() > 1 && pad <= *stack.last().unwrap() { stack.pop(); } if pad > *stack.last().unwrap() { open(&mut out, &format!("a{}", (stack.len() - 1).min(8))); doc.text(t.trim_end(), &mut out); para = true; continue; } stack.clear(); }
        // четыре пробела вне списка — код
        if !para && pad >= 4 && stack.is_empty() {
            let from = i - 1; while i < lines.len() && (width(lines[i]) >= 4 || lines[i].trim().is_empty() && i + 1 < lines.len() && width(lines[i + 1]) >= 4) { i += 1; }
            open(&mut out, "c"); out.push_str(&lines[from..i].iter().map(|l| dedent(l, 4)).collect::<Vec<_>>().join("\n")); continue;
        }
        if para { out.push('\n'); } else { open(&mut out, "p"); para = true; }
        doc.text(t.trim_end().trim_end_matches('\\'), &mut out);
    }
    out
}

#[cfg(test)]
mod tests {
    use super::parse;
    fn show(s: &str) -> String { parse(s).replace('\x1e', "¶").replace('\x1f', ":").replace('\x02', "^").replace('\x03', "→") }

    #[test]
    fn blocks() {
        assert_eq!(show("# Да\nтекст **жирный** и *курсив*\n\n- раз\n  - два\n3. три\n- [x] готово"), "¶h1:Да¶p:текст ^bжирный^b и ^iкурсив^i¶l0:раз¶l1:два¶n0.3:три¶x0:готово");
        assert_eq!(show("```rust\nlet a = 1;\n**не жирный**\n```\nпосле"), "¶crust:let a = 1;\n**не жирный**¶p:после");
        assert_eq!(show("|a|b|\n|---|:-:|\n|1|`x\\|y`|"), "¶Tlc:a\tb¶t:1\t^cx|y^c");
        assert_eq!(show("> раз\n> два\n---"), "¶q:раз\nдва¶r:");
    }
    #[test]
    fn inline_marks() {
        assert_eq!(show("snake_case и 2*3*4 и __два__"), "¶p:snake_case и 2*3*4 и ^bдва^b");
        assert_eq!(show("[сайт](https://a.b/c_(d)) и https://x.y/z."), "¶p:^lhttps://a.b/c_(d)→сайт^l и ^lhttps://x.y/z→https://x.y/z^l.");
        assert_eq!(show("\\*нет\\*"), "¶p:*нет*");
    }
    #[test]
    fn rich_marks() {
        assert_eq!(show("***a*** **b *c*** *d **e***"), "¶p:^b^ia^i^b ^bb ^ic^i^b ^id ^be^b^i");
        assert_eq!(show("==x== ++y++ ||z|| H~2~O x^2^ ~ст~ <u>u</u> <kbd>Ctrl</kbd> <mark>m</mark>"), "¶p:^hx^h ^uy^u ^pz^p H^_2^_O x^^2^^ ^sст^s ^uu^u ^kCtrl^k ^hm^h");
        assert_eq!(show("$a_1 + b*2*$ и \\(x^2\\), но $5 и $10, a == b"), "¶p:^ma_1 + b*2*^m и ^mx^2^m, но $5 и $10, a == b");
        assert_eq!(show("![кот](https://a.b/c.png \"t\") [т][1] <https://q.w> www.e.r [^2]\n\n[1]: https://z.x"), "¶p:^ghttps://a.b/c.png→кот^g ^lhttps://z.x→т^l ^lhttps://q.w→https://q.w^l ^lhttps://www.e.r→www.e.r^l ^f2^f");
        assert_eq!(show("&lt;b&gt; &#8364; :fire: 10:30 <div class=x> List<int> a<b"), "¶p:<b> € 🔥 10:30  List<int> a<b");
        assert_eq!(show("a<br>b c++ и d++"), "¶p:a\nb c++ и d++");
    }
    #[test]
    fn rich_blocks() {
        assert_eq!(show("Заголовок\n===\nвторой\n---\n"), "¶h1:Заголовок¶h2:второй");
        assert_eq!(show("$$\n\\frac{a}{b}\n$$\n\\[ x \\]\n$$y$$"), "¶m:\\frac{a}{b}¶m:x¶m:y");
        assert_eq!(show("> [!WARNING] Осторожно\n> - a\n\n> x\n>\n> > y"), "¶Nwarning→Осторожно:- a¶Q:x\n\n> y");
        assert_eq!(show("<details><summary>Ещё **да**</summary>\n\nтекст\n- a\n</details>\nпосле"), "¶DЕщё ^bда^b:текст\n- a¶p:после");
        assert_eq!(show("1. a\n   - b\n     продолжение\n\n     ещё\n2. c\n\nконец"), "¶n0.1:a¶l1:b\nпродолжение¶a1:ещё¶n0.2:c¶p:конец");
        assert_eq!(show("1. a\n   - b\n     - c\n\n   к первому"), "¶n0.1:a¶l1:b¶l2:c¶a0:к первому");
        assert_eq!(show("Слово\n: раз\n: два\n\n[^1]: сноска\n  дальше"), "¶d:Слово\u{4}раз\nдва¶f1:сноска\nдальше");
        assert_eq!(show("текст\n\n    код\n      ещё\n\n- п\n    - в"), "¶p:текст¶c:код\n  ещё¶l0:п¶l1:в");
        assert_eq!(show("|a|`x|y`|\n|--:|---|\n|1||"), "¶Trl:a\t^cx|y^c¶t:1\t");
    }
    #[test]
    fn unfinished_and_hostile() {
        assert_eq!(show("```py\nprint(1"), "¶cpy:print(1");
        assert_eq!(show("вот **нед"), "¶p:вот **нед");
        // любой обрыв посреди ответа не должен падать
        let full = "# З\n1. **а** `б` [в](г) ~~д~~\n```x\nкод\n```\n|a|b|\n|-|-|\n|1|2|\n> ц *е*\n> [!TIP]\n<details><summary>Ё</summary>\nİ\n</details>\n$$\nx\n$$\nт\n: о\n[^1]: с ==h== ||p|| ![k](u) <a href='x'>я</a> &amp; \\(м\\)";
        for (i, _) in full.char_indices() { parse(&full[..i]); }
        for s in ["[", "[]()", "**", "****", "`", "``", "|\n|-", "#", "\\", "* ", "_ _", "[a](", "```", "~~~~", "$", "$$", "\\[", "\\(", "\\", "<", "<b>", "</b>", "<a href=", "<!--", "<details", "<details></summary><summary>", "[^", "[^]:", "![", "==", "^", ":", "&#xffffffff;", "> [!", ">", ": ", "    "] { parse(s); }
        parse(&"*[_".repeat(300)); parse(&"<b>".repeat(400)); parse(&"> ".repeat(500)); parse(&"[[".repeat(500)); parse(&"***a".repeat(200));
    }
}
