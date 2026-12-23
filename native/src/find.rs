//! Быстрый поиск островка: насколько название подходит к набранному, 0…100. Понимает начало слова, первые буквы,
//! чужую раскладку («ntktuhfv»), русскую запись латинских имён и опечатки.

const EN: &str = "qwertyuiop[]asdfghjkl;'zxcvbnm,.`";
const RU: &str = "йцукенгшщзхъфывапролджэячсмитьбюё";

fn swap(q: &[char]) -> Vec<char> {
    let (en, ru): (Vec<char>, Vec<char>) = (EN.chars().collect(), RU.chars().collect());
    q.iter().map(|c| en.iter().position(|x| x == c).map(|i| ru[i]).or_else(|| ru.iter().position(|x| x == c).map(|i| en[i])).unwrap_or(*c)).collect()
}

const LAT: [&str; 32] = ["a", "b", "v", "g", "d", "e", "zh", "z", "i", "y", "k", "l", "m", "n", "o", "p", "r", "s", "t", "u", "f", "h", "ts", "ch", "sh", "sch", "", "y", "", "e", "yu", "ya"];

fn latin(q: &[char]) -> Vec<char> {
    let mut s = String::new();
    for &c in q {
        match c {
            'а'..='я' => s.push_str(LAT[c as usize - 'а' as usize]),
            'ё' | 'є' => s.push('e'),
            'і' | 'ї' => s.push('i'),
            _ => s.push(c),
        }
    }
    s.chars().collect()
}

fn gap(c: char) -> bool { c.is_whitespace() || matches!(c, '-' | '_' | '.') }

fn raw(n: &[char], q: &[char]) -> f32 {
    if q.is_empty() { return 0.0; }
    if n == q { return 100.0; }
    let more = n.len() as f32 - q.len() as f32;
    if n.starts_with(q) { return 92.0 - (more * 0.15).min(10.0); }
    let mut inside = false;
    for i in 1..(n.len() + 1).saturating_sub(q.len()) {
        if n[i..].starts_with(q) {
            if gap(n[i - 1]) || matches!(n[i - 1], '(' | '«' | '"') { return 82.0; }
            inside = true;
        }
    }
    if q.len() >= 2 {
        let first = n.iter().enumerate().filter(|&(i, c)| (c.is_alphanumeric() || *c == '_') && (i == 0 || gap(n[i - 1]))).map(|(_, c)| c);
        if first.zip(q).filter(|(a, b)| a == b).count() == q.len() { return 74.0; }
    }
    if q.len() < 3 { return 0.0; }
    if inside { return 64.0; }
    let mut j = 0;
    for c in n { if j < q.len() && *c == q[j] { j += 1; } }
    if j == q.len() { (44.0 - more * 0.6).max(20.0) } else { 0.0 }
}

/// Запрос, подготовленный один раз на все названия.
pub struct Query { text: String, forms: Vec<Vec<char>> }

impl Query {
    pub fn new(q: &str) -> Self {
        let text = q.to_lowercase();
        let q: Vec<char> = text.chars().collect();
        let mut forms = vec![q.clone()];
        if q.len() >= 3 {
            let other = swap(&q);
            forms.push(latin(&q));
            forms.push(latin(&other));
            forms.push(other);
        }
        Query { text, forms }
    }

    /// typos — прощать опечатки: такие находки всегда ниже точных.
    pub fn score(&self, name: &str, typos: bool) -> f32 {
        let n: Vec<char> = name.chars().flat_map(char::to_lowercase).collect();
        let mut s = raw(&n, &self.forms[0]);
        if s < 60.0 { for f in &self.forms[1..] { s = s.max(raw(&n, f) * 0.95); } }
        if s == 0.0 && typos && self.forms[0].len() >= 4 {
            let near = crate::seek::score(&self.text, name);
            if near >= 0.62 { s = near * 36.0; }
        }
        s
    }
}

#[cfg(test)]
mod tests {
    use super::Query;
    fn s(q: &str, n: &str) -> f32 { Query::new(q).score(n, true) }

    #[test]
    fn finds() {
        assert_eq!(s("telegram", "Telegram"), 100.0);
        assert!(s("tel", "Telegram") > 90.0);
        assert_eq!(s("code", "Visual Studio Code"), 82.0);
        assert_eq!(s("vsc", "Visual Studio Code"), 74.0);
        assert!(s("ntktuhfv", "Telegram") > 90.0 && s("телеграм", "Telegram") > 90.0);
        let typo = s("телегарм", "Telegram");
        assert!(typo > 0.0 && typo < 40.0, "{typo}");
        assert_eq!(s("погода", "Google Chrome"), 0.0);
        assert_eq!(s("", "x"), 0.0);
        assert_eq!(s("длинный запрос", "x"), 0.0);
    }
}
