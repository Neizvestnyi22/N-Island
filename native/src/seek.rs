//! Нечёткий поиск: «хром» находит Chrome, «настройку» — «Настройки», «дискорт» — Discord.
//! Нужен голосу (распознаватель пишет названия по-русски), поиску по перепискам и поиску кнопок на экране.

fn plain(s: &str) -> Vec<String> {
    let mut res = vec![String::new()];
    for c in s.chars().flat_map(char::to_lowercase) {
        let c = if c == 'ё' { 'е' } else { c };
        if c.is_alphanumeric() { res.last_mut().unwrap().push(c); } else if !res.last().unwrap().is_empty() { res.push(String::new()); }
    }
    if res.last().unwrap().is_empty() { res.pop(); }
    res
}

/// Как слово звучит, латиницей: одинаково для «хром» и «chrome».
fn sound(w: &str) -> String {
    let mut s = String::with_capacity(w.len());
    for c in w.chars() {
        s.push_str(match c {
            'а' => "a", 'б' => "b", 'в' => "v", 'г' | 'ґ' => "g", 'д' => "d", 'е' | 'э' | 'є' => "e", 'ж' => "j", 'з' => "z", 'и' | 'й' | 'ы' | 'і' | 'ї' => "i", 'к' => "k", 'л' => "l", 'м' => "m", 'н' => "n",
            'о' => "o", 'п' => "p", 'р' => "r", 'с' => "s", 'т' => "t", 'у' => "u", 'ф' => "f", 'х' => "h", 'ц' => "ts", 'ч' => "ch", 'ш' | 'щ' => "sh", 'ъ' | 'ь' => "", 'ю' => "u", 'я' => "a",
            _ => { s.push(c); continue }
        });
    }
    for (a, b) in [("ph", "f"), ("ck", "k"), ("ee", "i"), ("ea", "i"), ("oo", "u"), ("ou", "u"), ("ow", "o"), ("gh", "g"), ("kh", "h"), ("chr", "hr"), ("tch", "ch"), ("dj", "j"), ("dg", "j"), ("qu", "kv"), ("x", "ks"), ("th", "t")] { s = s.replace(a, b); }
    let mut out = String::new();
    let v: Vec<char> = s.chars().collect();
    for (i, &c) in v.iter().enumerate() {
        let n = v.get(i + 1).copied().unwrap_or(' ');
        let c = match c { 'c' if n == 'h' => 'c', 'c' if matches!(n, 'e' | 'i' | 'y') => 's', 'c' | 'q' => 'k', 'w' => 'v', 'y' => 'i', 'z' => 's', _ => c };
        if out.chars().last() != Some(c) || c.is_ascii_digit() { out.push(c); }
    }
    // немая «e» в конце: chrome, compose
    if out.len() > 3 && out.ends_with('e') { out.pop(); }
    out
}

fn distance(a: &[char], b: &[char], most: usize) -> usize {
    if a.len().abs_diff(b.len()) > most { return most + 1; }
    let mut row: Vec<usize> = (0..=b.len()).collect();
    for (i, x) in a.iter().enumerate() {
        let mut diag = row[0];
        row[0] = i + 1;
        for (j, y) in b.iter().enumerate() {
            let up = row[j + 1];
            row[j + 1] = if x == y { diag } else { 1 + diag.min(up).min(row[j]) };
            diag = up;
        }
    }
    row[b.len()]
}

fn word(q: &str, t: &str) -> f32 {
    if q == t { return 1.0; }
    let (a, b): (Vec<char>, Vec<char>) = (q.chars().collect(), t.chars().collect());
    let (n, m) = (a.len(), b.len());
    if n == 0 || m == 0 { return 0.0; }
    if q.chars().all(|c| c.is_ascii_digit()) { return 0.0; } // 3 и 13 — разные числа
    let same = a.iter().zip(&b).take_while(|(x, y)| x == y).count();
    let (short, long) = (n.min(m), n.max(m));
    if same == n && n >= 2 { return 0.95 - 0.35 * (m - n) as f32 / m as f32; }
    // другое окончание: «настройку» и «настройки»
    if same >= 3 && same * 10 >= long * 6 { return 0.86 - 0.3 * (long - same) as f32 / long as f32; }
    let most = if short >= 8 { 2 } else if short >= 4 { 1 } else { 0 };
    let d = distance(&a, &b, most);
    if d <= most && most > 0 { return 0.78 - 0.1 * d as f32; }
    if n >= 4 && m > n && b.windows(n).any(|w| w == a) { return 0.55; }
    0.0
}

/// Насколько текст подходит к запросу, 0…1.
pub fn score(query: &str, text: &str) -> f32 {
    let (q, t) = (plain(query), plain(text));
    if q.is_empty() || t.is_empty() { return 0.0; }
    let (qs, ts): (Vec<String>, Vec<String>) = (q.iter().map(|w| sound(w)).collect(), t.iter().map(|w| sound(w)).collect());
    let whole: String = t.concat();
    let (mut sum, mut all) = (0.0, 0.0);
    for (i, w) in q.iter().enumerate() {
        let weight = (w.chars().count() as f32).sqrt();
        let mut best = 0.0f32;
        for (j, x) in t.iter().enumerate() {
            best = best.max(word(w, x)).max(word(&qs[i], &ts[j]) * 0.96);
        }
        // «Ютуб мьюзик» и YouTubeMusic: слово внутри слитного имени
        if best < 0.6 && qs[i].len() >= 4 && sound(&whole).contains(&qs[i]) { best = 0.6; }
        sum += best * weight;
        all += weight;
    }
    let part = sum / all;
    if part <= 0.0 { return 0.0; }
    // короткое точное имя важнее длинного, где то же слово стоит среди других
    let extra = (t.len() as f32 - q.len() as f32).max(0.0);
    let first = if word(&q[0], &t[0]).max(word(&qs[0], &ts[0])) > 0.7 { 0.04 } else { 0.0 };
    part * (0.96 - 0.1 * (extra / (extra + 4.0))) + first
}

#[cfg(test)]
mod tests {
    use super::score;
    fn best<'a>(q: &str, list: &[&'a str]) -> &'a str { list.iter().max_by(|a, b| score(q, a).total_cmp(&score(q, b))).unwrap() }

    #[test]
    fn spoken_names() {
        let apps = ["Google Chrome", "Discord", "Telegram", "Visual Studio Code", "Spotify", "Steam", "Photoshop 2026", "Настройки", "Калькулятор", "Проводник", "Блокнот", "OBS Studio", "YouTube Music", "Word", "Excel"];
        for (q, want) in [("хром", "Google Chrome"), ("дискорд", "Discord"), ("дискорт", "Discord"), ("телеграм", "Telegram"), ("телеграмм", "Telegram"), ("спотифай", "Spotify"), ("стим", "Steam"), ("фотошоп", "Photoshop 2026"),
            ("настройку", "Настройки"), ("калькулятора", "Калькулятор"), ("блокноте", "Блокнот"), ("ютуб мьюзик", "YouTube Music"), ("ворд", "Word"), ("эксель", "Excel"), ("вижуал студио", "Visual Studio Code")] {
            assert_eq!(best(q, &apps), want, "«{q}»: {:.2} против {:.2}", score(q, want), score(q, best(q, &apps)));
            assert!(score(q, want) > 0.5, "«{q}» {}", score(q, want));
        }
    }

    #[test]
    fn strangers_stay_low() {
        for (q, t) in [("погода", "Google Chrome"), ("закрыть", "Сохранить"), ("3", "13"), ("", "x"), ("да", "Загрузки")] { assert!(score(q, t) < 0.45, "«{q}» и «{t}»: {}", score(q, t)); }
        assert!(score("сохранить", "Сохранить") > score("сохранить", "Сохранить как"));
    }
}
