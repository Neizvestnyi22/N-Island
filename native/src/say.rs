//! Текст для чтения вслух: числа, время, даты, единицы, сокращения и знаки — словами на русском, украинском или английском.
//! Нейросетевой голос читает слова чисто, а «20 %» или «3.1.0» — как попало.

#[derive(Clone, Copy, PartialEq)]
pub enum Lang { Ru, Uk, En }
use Lang::*;

fn one(n: u64, fem: bool, l: Lang) -> &'static str {
    const RU: [&str; 20] = ["ноль", "один", "два", "три", "четыре", "пять", "шесть", "семь", "восемь", "девять", "десять", "одиннадцать", "двенадцать", "тринадцать", "четырнадцать", "пятнадцать", "шестнадцать", "семнадцать", "восемнадцать", "девятнадцать"];
    const UK: [&str; 20] = ["нуль", "один", "два", "три", "чотири", "п'ять", "шість", "сім", "вісім", "дев'ять", "десять", "одинадцять", "дванадцять", "тринадцять", "чотирнадцять", "п'ятнадцять", "шістнадцять", "сімнадцять", "вісімнадцять", "дев'ятнадцять"];
    const EN: [&str; 20] = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];
    match (l, n, fem) { (Ru, 1, true) => "одна", (Ru, 2, true) => "две", (Uk, 1, true) => "одна", (Uk, 2, true) => "дві", (Ru, ..) => RU[n as usize], (Uk, ..) => UK[n as usize], _ => EN[n as usize] }
}
const TENS: [[&str; 8]; 3] = [["двадцать", "тридцать", "сорок", "пятьдесят", "шестьдесят", "семьдесят", "восемьдесят", "девяносто"], ["двадцять", "тридцять", "сорок", "п'ятдесят", "шістдесят", "сімдесят", "вісімдесят", "дев'яносто"], ["twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"]];
const HUNDREDS: [[&str; 9]; 2] = [["сто", "двести", "триста", "четыреста", "пятьсот", "шестьсот", "семьсот", "восемьсот", "девятьсот"], ["сто", "двісті", "триста", "чотириста", "п'ятсот", "шістсот", "сімсот", "вісімсот", "дев'ятсот"]];
const BIG: [[[&str; 3]; 4]; 2] = [
    [["тысяча", "тысячи", "тысяч"], ["миллион", "миллиона", "миллионов"], ["миллиард", "миллиарда", "миллиардов"], ["триллион", "триллиона", "триллионов"]],
    [["тисяча", "тисячі", "тисяч"], ["мільйон", "мільйони", "мільйонів"], ["мільярд", "мільярди", "мільярдів"], ["трильйон", "трильйони", "трильйонів"]]];
const BIG_EN: [&str; 4] = ["thousand", "million", "billion", "trillion"];

/// Форма слова при числе: 1 файл, 2 файла, 5 файлов.
fn form(n: u64) -> usize { if n % 100 / 10 == 1 { 2 } else { match n % 10 { 1 => 0, 2..=4 => 1, _ => 2 } } }

fn small(n: u64, fem: bool, l: Lang, out: &mut Vec<&'static str>) {
    let li = l as usize;
    if n >= 100 { if l == En { out.push(one(n / 100, false, l)); out.push("hundred"); } else { out.push(HUNDREDS[li][(n / 100 - 1) as usize]); } }
    let r = n % 100;
    if r >= 20 { out.push(TENS[li][(r / 10 - 2) as usize]); if r % 10 > 0 { out.push(one(r % 10, fem, l)); } } else if r > 0 { out.push(one(r, fem, l)); }
}
pub fn number(n: u64, fem: bool, l: Lang) -> String {
    if n == 0 { return one(0, false, l).into(); }
    if n >= 1_000_000_000_000_000 { return digits(&n.to_string(), l); }
    let mut out = vec![];
    for k in (1..=4).rev() {
        let part = n / 1000u64.pow(k as u32) % 1000;
        if part == 0 { continue; }
        // «тысяча», а не «одна тысяча»
        if part > 1 || l == En { small(part, k == 1, l, &mut out); }
        out.push(if l == En { BIG_EN[k - 1] } else { BIG[l as usize][k - 1][form(part)] });
    }
    small(n % 1000, fem, l, &mut out);
    out.join(" ")
}
/// Телефон, код, длинный номер — по цифрам.
fn digits(s: &str, l: Lang) -> String { s.chars().filter_map(|c| c.to_digit(10)).map(|d| one(d as u64, false, l)).collect::<Vec<_>>().join(" ") }

/// Падеж числа — его задаёт слово перед ним или окончание слова после.
#[derive(Clone, Copy, PartialEq, Debug)]
enum Case { Nom, Acc, Gen, Dat, Ins, Pre }
use Case::*;

/// Малое число в косвенном падеже.
fn bent(n: u64, fem: bool, l: Lang, k: Case) -> String {
    let base = one(n, fem, l); if k == Nom || l == En { return base.into(); }
    if k == Acc { return if fem && n == 1 { "одну".into() } else { base.into() }; }
    let c = k as usize - 2; let ru = l == Ru;
    let irregular: Option<[&str; 4]> = match (n, fem) {
        (0, _) => Some(if ru { ["нуля", "нулю", "нулём", "нуле"] } else { ["нуля", "нулю", "нулем", "нулі"] }),
        (1, false) => Some(if ru { ["одного", "одному", "одним", "одном"] } else { ["одного", "одному", "одним", "одному"] }),
        (1, true) => Some(if ru { ["одной"; 4] } else { ["однієї", "одній", "однією", "одній"] }),
        (2, _) => Some(if ru { ["двух", "двум", "двумя", "двух"] } else { ["двох", "двом", "двома", "двох"] }),
        (3, _) => Some(if ru { ["трёх", "трём", "тремя", "трёх"] } else { ["трьох", "трьом", "трьома", "трьох"] }),
        (4, _) => Some(if ru { ["четырёх", "четырём", "четырьмя", "четырёх"] } else { ["чотирьох", "чотирьом", "чотирма", "чотирьох"] }),
        (8, _) if ru => Some(["восьми", "восьми", "восемью", "восьми"]), (6, _) if !ru => Some(["шести", "шести", "шістьма", "шести"]),
        (7, _) if !ru => Some(["семи", "семи", "сьома", "семи"]), (8, _) if !ru => Some(["восьми", "восьми", "вісьма", "восьми"]), _ => None,
    };
    if let Some(w) = irregular { return w[c].into(); }
    if k == Ins { return format!("{base}{}", if ru { "ю" } else { "ма" }); }
    format!("{}и", base.trim_end_matches('ь'))
}
fn bent_tens(t: u64, l: Lang, k: Case) -> String {
    let base = TENS[l as usize][t as usize - 2]; if matches!(k, Nom | Acc) || l == En { return base.into(); }
    match (t, l, k) {
        (4, ..) => "сорока".into(), (9, Ru, _) => "девяноста".into(), (9, ..) => "дев'яноста".into(), (2 | 3, Ru, Ins) => format!("{base}ю"), (2 | 3, _, Ins) => format!("{base}ма"), (2 | 3, ..) => format!("{}и", base.trim_end_matches('ь')),
        (_, Ru, Ins) => format!("{}десятью", bent(t, false, Ru, Ins)), (_, Ru, _) => format!("{}десяти", bent(t, false, Ru, Gen)), (.., Ins) => format!("{base}ятьма"), _ => format!("{base}яти"),
    }
}
/// Число целиком в нужном падеже: до двухсот пятидесяти, к пяти, с тремя.
fn cased(n: u64, fem: bool, l: Lang, k: Case) -> String {
    if n == 0 { return bent(0, false, l, k); }
    if k == Nom || l == En || n >= 1_000_000_000_000_000 { return number(n, fem, l); }
    let part = |n: u64, fem: bool, out: &mut Vec<String>| {
        if n >= 100 { let h = n / 100; out.push(if k == Acc { HUNDREDS[l as usize][h as usize - 1].into() } else if h == 1 { "ста".into() } else { bent(h, false, l, k) + ["сот", "стам", "стами", "стах"][k as usize - 2] }); }
        let r = n % 100;
        if r >= 20 { out.push(bent_tens(r / 10, l, k)); if r % 10 > 0 { out.push(bent(r % 10, fem, l, k)); } } else if r > 0 { out.push(bent(r, fem, l, k)); }
    };
    let mut out = vec![];
    for b in (1..=4).rev() {
        let m = n / 1000u64.pow(b as u32) % 1000; if m == 0 { continue; }
        if m > 1 { part(m, b == 1, &mut out); }
        let w = BIG[l as usize][b - 1]; let single = form(m) == 0; let stem = w[0].trim_end_matches('а');
        let i = match k { Gen => 0, Dat => 1, Ins => 2, _ => 3 };
        out.push(match (k, b == 1, single) {
            (Acc, true, true) => format!("{stem}у"), (Acc, ..) => w[form(m)].into(), (Gen, _, false) => w[2].into(), (_, _, false) => format!("{stem}{}", ["", "ам", "ами", "ах"][i]),
            (_, true, _) => format!("{stem}{}", if l == Ru { ["и", "е", "ей", "е"][i] } else { ["і", "і", "ею", "і"][i] }), _ => format!("{stem}{}", if l == Ru { ["а", "у", "ом", "е"][i] } else { ["а", "у", "ом", "і"][i] }),
        });
    }
    part(n % 1000, fem, &mut out);
    out.join(" ")
}
/// Единица при числе в нужном падеже: до двух процентов, к пяти минутам.
fn unit_word(w: &[&str; 4], fem: bool, n: u64, l: Lang, k: Case) -> String {
    let single = form(n) == 0;
    if l == En { return w[(n != 1) as usize].into(); }
    if w[0] == w[3] || k == Nom { return w[form(n)].into(); }
    if k == Gen { return w[if single { 3 } else { 2 }].into(); }
    if k == Acc { return if single && fem { let mut t: String = w[0].chars().take(w[0].chars().count() - 1).collect(); t.push(if w[0].ends_with('я') { 'ю' } else { 'у' }); t } else { w[form(n)].into() }; }
    let (head, tail) = w[3].split_once(' ').map_or((w[3], ""), |(a, b)| (a, b));
    let mut stem: Vec<char> = head.chars().collect(); let v = stem.pop().unwrap_or(' ');
    let soft = v == 'я' || v == 'і' || v == 'и' && l == Ru && !stem.last().is_some_and(|x| "кгх".contains(*x));
    let i = match k { Dat => 0, Ins => 1, _ => 2 };
    let end = if !single { if soft { ["ям", "ями", "ях"][i] } else { ["ам", "ами", "ах"][i] } }
        else if fem { if l == Ru { ["е", if soft { "ей" } else { "ой" }, "е"][i] } else { ["і", if soft { "ею" } else { "ою" }, "і"][i] } }
        else if soft { if l == Ru { ["ю", "ём", "е"][i] } else { ["ю", "ем", "і"][i] } } else if l == Ru { ["у", "ом", "е"][i] } else { ["у", "ом", "і"][i] };
    let mut r: String = stem.into_iter().collect(); r.push_str(end); if !tail.is_empty() { r.push(' '); r.push_str(tail); } r
}

/// Порядковое в родительном: двадцать третьего (дня), двадцать шестого (года).
fn ordinal(n: u64, l: Lang) -> String {
    const RU: [&str; 20] = ["", "первого", "второго", "третьего", "четвёртого", "пятого", "шестого", "седьмого", "восьмого", "девятого", "десятого", "одиннадцатого", "двенадцатого", "тринадцатого", "четырнадцатого", "пятнадцатого", "шестнадцатого", "семнадцатого", "восемнадцатого", "девятнадцатого"];
    const UK: [&str; 20] = ["", "першого", "другого", "третього", "четвертого", "п'ятого", "шостого", "сьомого", "восьмого", "дев'ятого", "десятого", "одинадцятого", "дванадцятого", "тринадцятого", "чотирнадцятого", "п'ятнадцятого", "шістнадцятого", "сімнадцятого", "вісімнадцятого", "дев'ятнадцятого"];
    const RT: [&str; 8] = ["двадцатого", "тридцатого", "сорокового", "пятидесятого", "шестидесятого", "семидесятого", "восьмидесятого", "девяностого"];
    const UT: [&str; 8] = ["двадцятого", "тридцятого", "сорокового", "п'ятдесятого", "шістдесятого", "сімдесятого", "вісімдесятого", "дев'яностого"];
    let r = n % 100;
    let head = if n >= 100 { number(n - r, false, l) + " " } else { String::new() };
    if r == 0 || l == En { return number(n, false, l); }
    let (o, t) = if l == Ru { (RU, RT) } else { (UK, UT) };
    head + &if r < 20 { o[r as usize].to_string() } else if r.is_multiple_of(10) { t[(r / 10 - 2) as usize].to_string() } else { format!("{} {}", TENS[l as usize][(r / 10 - 2) as usize], o[(r % 10) as usize]) }
}
/// Порядковое в любой форме: первый, первая, первой, первому… Буква — форма: n муж., g род., d дат., p предл., i твор., f жен., u жен. вин., o жен. косв., q жен. род., e средний, y множ., x множ. род.
fn ord(n: u64, l: Lang, how: char) -> String {
    if l == En {
        const EN: [&str; 20] = ["", "first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth", "tenth", "eleventh", "twelfth", "thirteenth", "fourteenth", "fifteenth", "sixteenth", "seventeenth", "eighteenth", "nineteenth"];
        let r = n % 100; if r == 0 { return number(n, false, l) + "th"; }
        let head = if n >= 100 { number(n - r, false, l) + " " } else { String::new() };
        return head + &if r < 20 { EN[r as usize].to_string() } else if r % 10 == 0 { TENS[2][(r / 10 - 2) as usize].trim_end_matches('y').to_string() + "ieth" } else { format!("{} {}", TENS[2][(r / 10 - 2) as usize], EN[(r % 10) as usize]) };
    }
    let g = if n == 2000 { if l == Ru { "двухтысячного".to_string() } else { "двохтисячного".into() } } else { ordinal(n, l) };
    let i = "ngdpifuoqeyx".find(how).unwrap_or(1); if i == 1 { return g; }
    if let Some(h) = g.strip_suffix("третьего") { return h.to_string() + ["третий", "", "третьему", "третьем", "третьим", "третья", "третью", "третьей", "третьей", "третье", "третьи", "третьих"][i]; }
    if let Some(h) = g.strip_suffix("третього") { return h.to_string() + ["третій", "", "третьому", "третьому", "третім", "третя", "третю", "третій", "третьої", "третє", "треті", "третіх"][i]; }
    let Some(h) = g.strip_suffix("ого") else { return g };
    if l == Uk { return h.to_string() + ["ий", "", "ому", "ому", "им", "а", "у", "ій", "ої", "е", "і", "их"][i]; }
    if i == 0 { return h.to_string() + if ["втор", "шест", "седьм", "восьм", "сороков"].iter().any(|w| h.ends_with(w)) { "ой" } else { "ый" }; }
    h.to_string() + ["", "", "ому", "ом", "ым", "ая", "ую", "ой", "ой", "ое", "ые", "ых"][i]
}
/// «5-й», «2-я», «90-е», «21st»: какая форма и сколько букв занимает хвост.
fn tail(c: &[char], e: usize, n: u64, l: Lang) -> Option<(char, usize)> {
    let dash = matches!(c.get(e), Some('-' | '‑')); if !dash && l != En { return None; }
    let a = e + (dash && l != En) as usize; let mut b = a; while letter(c, b) { b += 1; } if b == a || b - a > 3 { return None; }
    let t: String = c[a..b].iter().collect::<String>().to_lowercase();
    let how = match (l, t.as_str()) {
        (En, "st" | "nd" | "rd" | "th") => 'n', (En, _) => return None,
        (Ru, "й" | "ый" | "ой" | "ий") | (Uk, "й" | "ий" | "ій") => 'n', (_, "го" | "ого" | "его") => 'g', (_, "му" | "ому") => 'd', (Ru, "м" | "ом") => 'p', (_, "ым" | "им" | "м") => 'i',
        (_, "я" | "ая" | "а" | "ша" | "га" | "та") => 'f', (_, "ю" | "ую" | "у" | "шу" | "гу" | "ту") => 'u', (Uk, "ї" | "ої") => 'q', (Ru, "е") if n >= 10 && n.is_multiple_of(10) => 'y', (_, "е" | "ое" | "ше" | "ге" | "те" | "є") => 'e', (_, "ые" | "ті" | "і" | "ви") => 'y', (_, "х" | "ых" | "их") => 'x', _ => return None,
    };
    Some((how, b))
}
fn word_at(c: &[char], i: usize) -> String { let mut e = i; while c.get(e).is_some_and(|x| x.is_alphabetic() || *x == '\'') { e += 1; } c[i..e].iter().collect::<String>().to_lowercase() }
/// Слово перед числом; у «5–10» — перед первым из двух.
fn before(c: &[char], i: usize) -> String {
    let mut e = i;
    if e > 1 && matches!(c[e - 1], '-' | '–' | '—') && c[e - 2].is_ascii_digit() { e -= 1; while e > 0 && c[e - 1].is_ascii_digit() { e -= 1; } }
    while e > 0 && matches!(c[e - 1], ' ' | '\u{a0}' | '$' | '€') { e -= 1; }
    let mut a = e; while a > 0 && c[a - 1].is_alphabetic() { a -= 1; }
    c[a..e].iter().collect::<String>().to_lowercase()
}
fn case(prev: &str, next: &str, n: u64, l: Lang) -> Case {
    if l == En { return Nom; }
    let long = next.chars().count() > 3; let one = form(n) == 0;
    if long && next.ends_with("ами") || long && next.ends_with("ями") { return Ins; }
    if long && (next.ends_with("ах") || next.ends_with("ях")) { return Pre; }
    if l == Ru { match prev {
        "до" | "от" | "из" | "с" | "со" | "около" | "более" | "менее" | "больше" | "меньше" | "после" | "без" | "у" | "для" | "кроме" | "свыше" | "порядка" | "среди" | "против" | "вместо" | "выше" | "ниже" | "старше" | "младше" => return Gen,
        "к" | "ко" | "благодаря" | "согласно" => return Dat, "между" | "над" | "перед" => return Ins, "при" | "о" | "об" => return Pre, _ => {}
    } } else { match prev {
        "до" | "від" | "з" | "із" | "зі" | "близько" | "більше" | "менше" | "після" | "без" | "для" | "біля" | "крім" | "серед" | "проти" | "замість" | "вище" | "нижче" => return Gen, "між" | "над" | "перед" => return Ins, "при" => return Pre, _ => {}
    } }
    if one && (next.ends_with('у') || next.ends_with('ю')) || matches!(prev, "через" | "за" | "в" | "у" | "на" | "про" | "по" | "ещё" | "ще") { return Acc; }
    Nom
}
const MONTHS: [[&str; 12]; 3] = [["января", "февраля", "марта", "апреля", "мая", "июня", "июля", "августа", "сентября", "октября", "ноября", "декабря"], ["січня", "лютого", "березня", "квітня", "травня", "червня", "липня", "серпня", "вересня", "жовтня", "листопада", "грудня"], ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"]];

/// Единица после числа: как пишется, женский ли род, три формы и родительный для дробей.
struct Unit { mark: &'static [&'static str], fem: bool, w: [[&'static str; 4]; 3] }
const UNITS: [Unit; 22] = [
    Unit { mark: &["%"], fem: false, w: [["процент", "процента", "процентов", "процента"], ["відсоток", "відсотки", "відсотків", "відсотка"], ["percent", "percent", "percent", "percent"]] },
    Unit { mark: &["ГБ", "GB", "Гб"], fem: false, w: [["гигабайт", "гигабайта", "гигабайт", "гигабайта"], ["гігабайт", "гігабайти", "гігабайтів", "гігабайта"], ["gigabyte", "gigabytes", "gigabytes", "gigabytes"]] },
    Unit { mark: &["МБ", "MB", "Мб"], fem: false, w: [["мегабайт", "мегабайта", "мегабайт", "мегабайта"], ["мегабайт", "мегабайти", "мегабайтів", "мегабайта"], ["megabyte", "megabytes", "megabytes", "megabytes"]] },
    Unit { mark: &["КБ", "KB", "Кб"], fem: false, w: [["килобайт", "килобайта", "килобайт", "килобайта"], ["кілобайт", "кілобайти", "кілобайтів", "кілобайта"], ["kilobyte", "kilobytes", "kilobytes", "kilobytes"]] },
    Unit { mark: &["ТБ", "TB"], fem: false, w: [["терабайт", "терабайта", "терабайт", "терабайта"], ["терабайт", "терабайти", "терабайтів", "терабайта"], ["terabyte", "terabytes", "terabytes", "terabytes"]] },
    Unit { mark: &["°C", "°С", "°"], fem: false, w: [["градус", "градуса", "градусов", "градуса"], ["градус", "градуси", "градусів", "градуса"], ["degree", "degrees", "degrees", "degrees"]] },
    Unit { mark: &["₽", "руб.", "руб"], fem: false, w: [["рубль", "рубля", "рублей", "рубля"], ["рубль", "рублі", "рублів", "рубля"], ["ruble", "rubles", "rubles", "rubles"]] },
    Unit { mark: &["₴", "грн.", "грн"], fem: true, w: [["гривна", "гривны", "гривен", "гривны"], ["гривня", "гривні", "гривень", "гривні"], ["hryvnia", "hryvnias", "hryvnias", "hryvnias"]] },
    Unit { mark: &["$"], fem: false, w: [["доллар", "доллара", "долларов", "доллара"], ["долар", "долари", "доларів", "долара"], ["dollar", "dollars", "dollars", "dollars"]] },
    Unit { mark: &["€"], fem: false, w: [["евро", "евро", "евро", "евро"], ["євро", "євро", "євро", "євро"], ["euro", "euros", "euros", "euros"]] },
    Unit { mark: &["км/ч", "км/год", "km/h"], fem: false, w: [["километр в час", "километра в час", "километров в час", "километра в час"], ["кілометр на годину", "кілометри на годину", "кілометрів на годину", "кілометра на годину"], ["kilometer per hour", "kilometers per hour", "kilometers per hour", "kilometers per hour"]] },
    Unit { mark: &["м/с", "m/s"], fem: false, w: [["метр в секунду", "метра в секунду", "метров в секунду", "метра в секунду"], ["метр на секунду", "метри на секунду", "метрів на секунду", "метра на секунду"], ["meter per second", "meters per second", "meters per second", "meters per second"]] },
    Unit { mark: &["км", "km"], fem: false, w: [["километр", "километра", "километров", "километра"], ["кілометр", "кілометри", "кілометрів", "кілометра"], ["kilometer", "kilometers", "kilometers", "kilometers"]] },
    Unit { mark: &["см", "cm"], fem: false, w: [["сантиметр", "сантиметра", "сантиметров", "сантиметра"], ["сантиметр", "сантиметри", "сантиметрів", "сантиметра"], ["centimeter", "centimeters", "centimeters", "centimeters"]] },
    Unit { mark: &["мм", "mm"], fem: false, w: [["миллиметр", "миллиметра", "миллиметров", "миллиметра"], ["міліметр", "міліметри", "міліметрів", "міліметра"], ["millimeter", "millimeters", "millimeters", "millimeters"]] },
    Unit { mark: &["мс", "ms"], fem: true, w: [["миллисекунда", "миллисекунды", "миллисекунд", "миллисекунды"], ["мілісекунда", "мілісекунди", "мілісекунд", "мілісекунди"], ["millisecond", "milliseconds", "milliseconds", "milliseconds"]] },
    Unit { mark: &["кг", "kg"], fem: false, w: [["килограмм", "килограмма", "килограммов", "килограмма"], ["кілограм", "кілограми", "кілограмів", "кілограма"], ["kilogram", "kilograms", "kilograms", "kilograms"]] },
    Unit { mark: &["мин.", "мин", "хв.", "хв", "min"], fem: true, w: [["минута", "минуты", "минут", "минуты"], ["хвилина", "хвилини", "хвилин", "хвилини"], ["minute", "minutes", "minutes", "minutes"]] },
    Unit { mark: &["сек.", "сек", "sec"], fem: true, w: [["секунда", "секунды", "секунд", "секунды"], ["секунда", "секунди", "секунд", "секунди"], ["second", "seconds", "seconds", "seconds"]] },
    Unit { mark: &["Гц", "Hz"], fem: false, w: [["герц", "герца", "герц", "герца"], ["герц", "герци", "герців", "герца"], ["hertz", "hertz", "hertz", "hertz"]] },
    Unit { mark: &["ч.", "ч", "год."], fem: false, w: [["час", "часа", "часов", "часа"], ["година", "години", "годин", "години"], ["hour", "hours", "hours", "hours"]] },
    Unit { mark: &["м", "г"], fem: false, w: [["", "", "", ""], ["", "", "", ""], ["", "", "", ""]] },
];
const WORDS: [(&str, [&str; 3]); 42] = [
    ("т. е.", ["то есть", "тобто", "that is"]), ("т.е.", ["то есть", "тобто", "that is"]), ("т. д.", ["так далее", "так далі", "so on"]), ("т.д.", ["так далее", "так далі", "so on"]), ("т. п.", ["тому подобное", "таке інше", "so on"]), ("т.п.", ["тому подобное", "таке інше", "so on"]), ("и др.", ["и другие", "та інші", "and others"]),
    ("напр.", ["например", "наприклад", "for example"]), ("наприкл.", ["например", "наприклад", "for example"]), ("e.g.", ["например", "наприклад", "for example"]), ("i.e.", ["то есть", "тобто", "that is"]), ("etc.", ["и так далее", "і так далі", "et cetera"]),
    ("Ctrl", ["контрол", "контрол", "control"]), ("Shift", ["шифт", "шифт", "shift"]), ("Alt", ["альт", "альт", "alt"]), ("Enter", ["энтер", "ентер", "enter"]), ("Esc", ["эскейп", "ескейп", "escape"]), ("Tab", ["таб", "таб", "tab"]), ("Delete", ["делит", "деліт", "delete"]), ("Win", ["виндовс", "віндовс", "windows"]), ("Windows", ["виндовс", "віндовс", "windows"]),
    ("C++", ["си плюс плюс", "сі плюс плюс", "C plus plus"]), ("C#", ["си шарп", "сі шарп", "C sharp"]), ("Wi-Fi", ["вай-фай", "вай-фай", "wai fai"]), ("WiFi", ["вай-фай", "вай-фай", "wai fai"]), ("Bluetooth", ["блютус", "блютуз", "bluetooth"]), ("USB", ["ю эс би", "ю ес бі", "U S B"]), ("API", ["эй пи ай", "ей пі ай", "A P I"]),
    ("ПК", ["пэ ка", "пе ка", "P C"]), ("ИИ", ["и и", "ші", "A I"]), ("ШІ", ["ші", "ше і", "A I"]), ("YouTube", ["ютуб", "ютуб", "YouTube"]), ("Google", ["гугл", "гугл", "Google"]), ("Telegram", ["телеграм", "телеграм", "Telegram"]), ("Chrome", ["хром", "хром", "Chrome"]), ("Slipstream", ["слипстрим", "сліпстрим", "slipstream"]), ("Python", ["пайтон", "пайтон", "Python"]), ("Linux", ["линукс", "лінукс", "Linux"]), ("Discord", ["дискорд", "діскорд", "Discord"]), ("Steam", ["стим", "стім", "Steam"]), ("Word", ["ворд", "ворд", "Word"]), ("Excel", ["эксель", "ексель", "Excel"]),
];

fn starts(c: &[char], i: usize, s: &str) -> Option<usize> { let mut k = i; for x in s.chars() { if c.get(k) != Some(&x) { return None; } k += 1; } Some(k - i) }
fn letter(c: &[char], i: usize) -> bool { c.get(i).is_some_and(|x| x.is_alphanumeric()) }

pub fn text(src: &str, l: Lang) -> String {
    let c: Vec<char> = src.chars().collect(); let li = l as usize;
    let mut out = String::with_capacity(src.len() * 2); let mut i = 0;
    let pad = |out: &mut String| if out.chars().last().is_some_and(|x| !x.is_whitespace() && !"(«\"„[-".contains(x)) { out.push(' '); };
    while i < c.len() {
        let free = i == 0 || !c[i - 1].is_alphanumeric();
        if free && !c[i].is_ascii_digit() && let Some((n, w)) = WORDS.iter().filter_map(|(k, w)| starts(&c, i, k).filter(|n| !letter(&c, i + n) || !k.ends_with(char::is_alphanumeric)).map(|n| (n, w[li]))).max_by_key(|x| x.0) {
            out.push_str(w); i += n; if c.get(i).is_some_and(|x| *x == '+') && c.get(i + 1).is_some_and(|x| x.is_alphanumeric()) { out.push(' '); i += 1; }
            continue;
        }
        if c[i].is_ascii_digit() && (free || !c[i - 1].is_ascii_alphanumeric()) { i = value(&c, i, l, &mut out); continue; }
        if matches!(c[i], '$' | '€' | '₽' | '₴') && c.get(i + 1).is_some_and(char::is_ascii_digit) {
            // знак денег перед числом: $5 — пять долларов
            let mut e = i + 1; while c.get(e).is_some_and(|x| x.is_ascii_digit() || matches!(x, '.' | ',') && c.get(e + 1).is_some_and(char::is_ascii_digit)) { e += 1; }
            let mut t: Vec<char> = c[i + 1..e].to_vec(); t.push(c[i]); value(&t, 0, l, &mut out); i = e; continue;
        }
        let word: &[&str; 3] = match c[i] {
            '&' => &["и", "і", "and"], '№' => &["номер", "номер", "number"], '=' => &["равно", "дорівнює", "equals"], '≈' | '~' => &["примерно", "приблизно", "about"], '×' => &["на", "на", "by"], '≥' => &["не меньше", "не менше", "at least"], '≤' => &["не больше", "не більше", "at most"],
            '+' if c.get(i + 1).is_some_and(|x| x.is_ascii_digit() || *x == ' ') => &["плюс", "плюс", "plus"], '−' | '-' if free && c.get(i + 1).is_some_and(char::is_ascii_digit) && (i == 0 || c[i - 1] == ' ') => &["минус", "мінус", "minus"],
            '→' | '⇒' | '›' | '▸' => &[",", ",", ","], '\n' => &[". ", ". ", ". "],
            '_' | '*' | '#' | '`' | '|' | '<' | '>' | '{' | '}' | '\\' | '^' | '•' | '…' | '/' => &[" ", " ", " "],
            // значки и эмодзи вслух не читаем
            x if x as u32 >= 0x2190 && x as u32 <= 0x2BFF || x as u32 >= 0x1F000 || x == '\u{fe0f}' || x == '\u{200d}' => &["", "", ""],
            x => { out.push(x); i += 1; continue; }
        };
        if word[li].starts_with(char::is_alphabetic) { pad(&mut out); out.push_str(word[li]); out.push(' '); } else { out.push_str(word[li]); }
        i += 1;
    }
    // лишние пробелы и точки, которые остались от знаков
    let mut r = String::with_capacity(out.len());
    for x in out.chars() {
        let last = r.chars().last();
        if x.is_whitespace() { if last.is_some_and(|y| y != ' ') { r.push(' '); } continue; }
        if matches!(x, '.' | ',' | '!' | '?' | ';' | ':') { while r.ends_with(' ') { r.pop(); } if r.is_empty() || x == '.' && r.ends_with(['.', '!', '?', ':', ',']) { continue; } }
        r.push(x);
    }
    r.trim().to_string()
}

/// Число с позиции i вместе с тем, что при нём: дробь, время, дата, версия, единица.
fn value(c: &[char], i: usize, l: Lang, out: &mut String) -> usize {
    let li = l as usize;
    let run = |a: usize| { let mut e = a; while c.get(e).is_some_and(char::is_ascii_digit) { e += 1; } e };
    let num = |a: usize, b: usize| c[a..b].iter().fold(0u64, |s, x| s.saturating_mul(10).saturating_add(*x as u64 - 48));
    let mut e = run(i);
    // «1 250 000»: пробелы между тройками
    let mut n = num(i, e);
    if e - i <= 3 { while matches!(c.get(e), Some(' ' | '\u{a0}' | '\u{202f}')) && run(e + 1) == e + 4 && !letter(c, e + 4) && n < 1_000_000_000 { n = n * 1000 + num(e + 1, e + 4); e += 4; } }
    let two = |a: usize| run(a) == a + 2;
    let gap = |out: &mut String| if out.chars().last().is_some_and(char::is_alphanumeric) { out.push(' '); };
    gap(out);
    let prev = before(c, i); let after = |e: usize| word_at(c, if matches!(c.get(e), Some(' ' | '\u{a0}' | '\u{202f}')) { e + 1 } else { e });
    let say = |k: Case, n: u64, fem: bool| cased(n, fem, l, k);
    if c.get(e) == Some(&':') && two(e + 1) && n < 100 {
        let m = num(e + 1, e + 3); let mut at = e + 3; let k = match case(&prev, "", n, l) { x @ (Gen | Dat) => x, _ => Nom };
        // по-украински часы порядковые: о дев'ятій, до п'ятнадцятої
        let mut t = if l == Uk && n > 0 && n < 25 && (k == Gen || matches!(prev.as_str(), "о" | "об")) { ord(n, l, if k == Gen { 'q' } else { 'o' }) } else { say(k, n, false) };
        let k = if l == Uk { Nom } else { k };
        let part = |m: u64| if m == 0 { if l == En { "o'clock".into() } else { "ноль ноль".replace("ноль", one(0, false, l)) } } else if m < 10 { format!("{} {}", if l == En { "oh" } else { one(0, false, l) }, say(k, m, false)) } else { say(k, m, false) };
        t.push(' '); t.push_str(&part(m));
        if c.get(at) == Some(&':') && two(at + 1) { t.push(' '); t.push_str(&part(num(at + 1, at + 3))); at += 3; }
        out.push_str(&t); return at;
    }
    let month = |w: &str| w.chars().count() > 2 && MONTHS[li].iter().any(|m| m.to_lowercase() == w);
    // 2026-12-23
    if e - i == 4 && c.get(e) == Some(&'-') && two(e + 1) && c.get(e + 3) == Some(&'-') && two(e + 4) && (1..=12).contains(&num(e + 1, e + 3)) && (1..=31).contains(&num(e + 4, e + 6)) {
        let (m, d) = (num(e + 1, e + 3) as usize - 1, num(e + 4, e + 6));
        out.push_str(&if l == En { format!("{} {}, {}", MONTHS[2][m], ord(d, l, 'n'), year_en(n)) } else { format!("{} {} {} {}", ordinal(d, l), MONTHS[li][m], ord(n, l, 'g'), ["года", "року"][li]) }); return e + 6;
    }
    if let Some((how, to)) = tail(c, e, n, l) && n > 0 && e - i <= 4 { out.push_str(&ord(n, l, how)); return to; }
    if (1..=31).contains(&n) && e - i <= 2 && !matches!(c.get(e), Some('.' | ',')) && (l != En && month(&after(e)) || l == En && month(&prev)) { out.push_str(&if l == En { ord(n, l, 'n') } else { ord(n, l, if matches!(prev.as_str(), "к" | "ко") { 'd' } else { 'g' }) }); return e; }
    if (1000..=2999).contains(&n) && e - i == 4 {
        let how = match (l, after(e).as_str()) { (Ru, "году") => 'p', (Uk, "році") => 'p', (Ru, "года") | (Uk, "року") => 'g', (Ru, "год") | (Uk, "рік") => 'n', (Ru, "годом") | (Uk, "роком") => 'i', _ => ' ' };
        if how != ' ' { out.push_str(&ord(n, l, how)); return e; }
        let short = c.get(e) == Some(&' ') && c.get(e + 2) == Some(&'.') && matches!((l, c[e + 1]), (Ru, 'г') | (Uk, 'р')) && (1900..=2100).contains(&n);
        if short || l != En && month(&prev) { out.push_str(&ord(n, l, if short && matches!(prev.as_str(), "в" | "у") { 'p' } else { 'g' })); out.push(' '); out.push_str(if short && matches!(prev.as_str(), "в" | "у") { ["году", "році"][li] } else { ["года", "року"][li] }); return e + 3 * short as usize; }
        if l == En && (month(&prev) || matches!(prev.as_str(), "in" | "since" | "by" | "from" | "of" | "until" | "year")) && n > 1100 { out.push_str(&year_en(n)); return e; }
    }
    // 1920x1080
    if matches!(c.get(e), Some('x' | 'х' | '×' | 'X' | 'Х')) && c.get(e + 1).is_some_and(char::is_ascii_digit) && n > 0 { out.push_str(&number(n, false, l)); out.push_str([" на ", " на ", " by "][li]); return value(c, e + 1, l, out); }
    let plain = |e: usize| l != En && { let w = after(e); ["минут", "секунд", "тысяч", "хвилин", "годин", "тисяч", "гривен", "гривн", "недел", "папк", "вкладк", "страниц", "книг", "песн", "кнопк", "строк", "картин", "программ", "програм", "тиждн", "сторін", "пісн", "теч", "ошибк", "помилк", "заметк", "нотатк", "задач", "верси", "версі"].iter().any(|x| w.starts_with(x)) && !w.starts_with("тиждн") };
    if matches!(c.get(e), Some('.' | ',')) && c.get(e + 1).is_some_and(char::is_ascii_digit) {
        let f = run(e + 1);
        if c[e] == '.' && c.get(f) == Some(&'.') && c.get(f + 1).is_some_and(char::is_ascii_digit) {
            let g = run(f + 1); let (d, m, y) = (n, num(e + 1, f), num(f + 1, g));
            if (1..=31).contains(&d) && (1..=12).contains(&m) && f - e == 3 && (g - f == 5 || g - f == 3) {
                let y = if y < 100 { 2000 + y } else { y };
                out.push_str(&if l == En { format!("{} {}, {}", MONTHS[2][m as usize - 1], number(d, false, l), number(y, false, l)) } else { format!("{} {} {} {}", ordinal(d, l), MONTHS[li][m as usize - 1], ordinal(y, l), if l == Ru { "года" } else { "року" }) });
                return g;
            }
            // версия или адрес: 3.1.0
            let mut at = e; let mut t = number(n, false, l);
            while c.get(at) == Some(&'.') && c.get(at + 1).is_some_and(char::is_ascii_digit) { let b = run(at + 1); t.push_str([" точка ", " крапка ", " point "][li]); t.push_str(&number(num(at + 1, b), false, l)); at = b; }
            out.push_str(&t); return at;
        }
        // 1,250 по-английски — тысяча двести пятьдесят
        if l == En && c[e] == ',' && f - e == 4 { out.push_str(&number(n * 1000 + num(e + 1, f), false, l)); return unit(c, f, 5, l, Nom, out); }
        let frac = &c[e + 1..f]; let v = num(e + 1, f); let hit = find(c, f); let fem = hit.is_some_and(|(u, _)| UNITS[u].fem || l == Uk && UNITS[u].mark[0] == "ч.") || plain(f);
        let k = case(&prev, &after(f), 5, l); let k = if k == Gen { Gen } else { Nom };
        // деньги: 41,72 грн — сорок одна гривна семьдесят две копейки
        if let Some((u, to)) = hit && frac.len() == 2 && matches!(UNITS[u].mark[0], "₽" | "₴" | "$" | "€") {
            let small = matches!(UNITS[u].mark[0], "₽" | "₴"); let w = if small { [["копейка", "копейки", "копеек", "копейки"], ["копійка", "копійки", "копійок", "копійки"], ["kopeck", "kopecks", "kopecks", "kopecks"]][li] } else { [["цент", "цента", "центов", "цента"], ["цент", "центи", "центів", "цента"], ["cent", "cents", "cents", "cents"]][li] };
            out.push_str(&format!("{} {}", say(k, n, UNITS[u].fem), unit_word(&UNITS[u].w[li], UNITS[u].fem, n, l, k)));
            if v > 0 { out.push_str(&format!(" {} {}", say(k, v, small), unit_word(&w, small, v, l, k))); }
            return to;
        }
        // GPT 4.5, версия 3.1 — это не «целых»
        if l != En && c[e] == '.' && hit.is_none() && (prev.chars().all(|x| x.is_ascii_alphabetic()) && !prev.is_empty() || prev.starts_with("верси") || prev.starts_with("версі")) { out.push_str(&format!("{} {} {}", number(n, false, l), ["точка", "крапка"][li], if frac[0] == '0' { digits(&frac.iter().collect::<String>(), l) } else { number(v, false, l) })); return f; }
        if l != En && v == 5 && frac.len() == 1 && n > 0 {
            if n == 1 { out.push_str(match (l, k == Gen, fem) { (Ru, true, _) => "полутора", (Ru, _, true) => "полторы", (Ru, ..) => "полтора", (_, false, true) => "півтори", _ => "півтора" }); return unit(c, f, 1, l, Gen, out); }
            out.push_str(&format!("{} {}", say(k, n, fem), ["с половиной", "з половиною"][li])); return unit(c, f, n, l, k, out);
        }
        if l == En { out.push_str(&format!("{} point {}", number(n, false, l), digits(&frac.iter().collect::<String>(), l))); }
        else if frac.len() <= 3 && v > 0 {
            let whole = if n % 10 == 1 && n % 100 != 11 { ["целая", "ціла"][li] } else { ["целых", "цілих"][li] };
            let p = [[["десятая", "десятых"], ["сотая", "сотых"], ["тысячная", "тысячных"]], [["десята", "десятих"], ["сота", "сотих"], ["тисячна", "тисячних"]]][li][frac.len() - 1][!(v % 10 == 1 && v % 100 != 11) as usize];
            if k == Gen { let e = |n| if form(n) == 0 { ["ой", "ої"][li] } else { ["ых", "их"][li] }; let q = [["десят", "десят"], ["сот", "сот"], ["тысячн", "тисячн"]][frac.len() - 1][li]; out.push_str(&format!("{} цел{} {} {q}{}", say(Gen, n, true).replace("цел", ""), e(n), say(Gen, v, true), e(v)).replace("цел", ["цел", "ціл"][li])); } else { out.push_str(&format!("{} {whole} {} {p}", number(n, true, l), number(v, true, l))); }
        } else if v == 0 { out.push_str(&say(k, n, fem)); return unit(c, f, n, l, k, out); }
        else { out.push_str(&format!("{} {} {}", number(n, false, l), ["точка", "крапка"][li], digits(&frac.iter().collect::<String>(), l))); }
        return unit(c, f, if l == En { 2 } else { 1 }, l, if l == En { Nom } else { Gen }, out);
    }
    // длинное число без пробелов и с нулём впереди — это номер, а не количество
    if e - i > 9 || e - i > 1 && c[i] == '0' { out.push_str(&digits(&c[i..e].iter().collect::<String>(), l)); return e; }
    let hit = find(c, e); let fem = hit.is_some_and(|(u, _)| UNITS[u].fem || l == Uk && UNITS[u].mark[0] == "ч.") || plain(e);
    let next = after(e); let k = case(&prev, if hit.is_some() { "" } else { &next }, n, l);
    // одно окно, одне повідомлення
    let neuter = l != En && form(n) == 0 && matches!(k, Nom | Acc) && hit.is_none() && (["окно", "слово", "место", "фото", "видео", "письмо", "устройство", "вікно", "місце", "відео"].contains(&next.as_str()) || ["ение", "ание", "ення", "ання"].iter().any(|x| next.ends_with(x)));
    let mut t = say(k, n, fem); if neuter && t.ends_with("один") { t.truncate(t.len() - "ин".len()); t.push_str(["но", "не"][li]); }
    out.push_str(&t);
    unit(c, e, n, l, k, out)
}
fn year_en(n: u64) -> String { let (a, b) = (n / 100, n % 100); if n / 10 == 200 || b == 0 { return number(n, false, En); } format!("{} {}{}", number(a, false, En), if b < 10 { "oh " } else { "" }, number(b, false, En)) }
fn find(c: &[char], e: usize) -> Option<(usize, usize)> {
    let k = if matches!(c.get(e), Some(' ' | '\u{a0}' | '\u{202f}')) { e + 1 } else { e };
    UNITS.iter().enumerate().take(21).flat_map(|(u, x)| x.mark.iter().map(move |m| (u, m))).filter_map(|(u, m)| starts(c, k, m).filter(|n| !letter(c, k + n) || !m.ends_with(char::is_alphanumeric)).map(|n| (u, k + n, n))).max_by_key(|x| x.2).map(|x| (x.0, if c[x.1 - 1] == '.' && (x.1 >= c.len() || c.get(x.1) == Some(&' ') && c.get(x.1 + 1).is_some_and(|y| y.is_uppercase())) { x.1 - 1 } else { x.1 }))
}
fn unit(c: &[char], e: usize, n: u64, l: Lang, k: Case, out: &mut String) -> usize {
    let Some((u, to)) = find(c, e) else { if letter(c, e) { out.push(' '); } return e };
    let x = &UNITS[u]; out.push(' '); out.push_str(&unit_word(&x.w[l as usize], x.fem || l == Uk && x.mark[0] == "ч.", n, l, k));
    if letter(c, to) { out.push(' '); }
    to
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn numbers() {
        for (n, s) in [(0, "ноль"), (1, "один"), (21, "двадцать один"), (112, "сто двенадцать"), (1000, "тысяча"), (2001, "две тысячи один"), (1250, "тысяча двести пятьдесят"), (5_300_040, "пять миллионов триста тысяч сорок")] { assert_eq!(number(n, false, Ru), s); }
        assert_eq!(number(22, true, Uk), "двадцять дві"); assert_eq!(number(1105, false, En), "one thousand one hundred five");
    }
    #[test]
    fn lines() {
        for (a, l, b) in [
            ("Громкость 20%, сейчас 15:30, заряд 87 %.", Ru, "Громкость двадцать процентов, сейчас пятнадцать тридцать, заряд восемьдесят семь процентов."),
            ("Открыл YouTube, версия 3.1.0.", Ru, "Открыл ютуб, версия три точка один точка ноль."),
            ("Найдено 1 250 файлов, это 2,5 ГБ.", Ru, "Найдено тысяча двести пятьдесят файлов, это два с половиной гигабайта."),
            ("Встреча 23.12.2026 в 9:05", Ru, "Встреча двадцать третьего декабря две тысячи двадцать шестого года в девять ноль пять"),
            ("Нажми Ctrl+C и т. д.", Ru, "Нажми контрол C и так далее"), ("Стоит $5 или 1 грн, −3°C", Ru, "Стоит пять долларов или одна гривна, минус три градуса"),
            ("Через 2 минуты и 21 мин.", Ru, "Через две минуты и двадцать одна минута."), ("Заряд 21%, 3 год. і 2 хв", Uk, "Заряд двадцять один відсоток, три години і дві хвилини"),
            ("Took 3 min, 1,250 files at 12:00", En, "Took three minutes, one thousand two hundred fifty files at twelve o'clock"), ("**Готово** 🎉 → `x`", Ru, "Готово, x"), ("код 0042, h264 и mp3", Ru, "код ноль ноль четыре два, h264 и mp3"),
            ("23 декабря в 9:05, к 1 января", Ru, "двадцать третьего декабря в девять ноль пять, к первому января"), ("в 2026 году и 2025 год", Ru, "в две тысячи двадцать шестом году и две тысячи двадцать пятый год"),
            ("до 5 минут, от 10 до 20%, около 250 файлов", Ru, "до пяти минут, от десяти до двадцати процентов, около двухсот пятидесяти файлов"), ("к 2 мин, с 3 файлами, в 4 папках", Ru, "к двум минутам, с тремя файлами, в четырёх папках"),
            ("через 1 минуту, за 1 мин", Ru, "через одну минуту, за одну минуту"), ("5-й шаг, 2-я вкладка, 3-го раза, 90-е", Ru, "пятый шаг, вторая вкладка, третьего раза, девяностые"),
            ("41,72 грн и $5.20", Ru, "сорок одна гривна семьдесят две копейки и пять долларов двадцать центов"), ("1,5 ГБ, 1,5 минуты, 0,3%", Ru, "полтора гигабайта, полторы минуты, ноль целых три десятых процента"),
            ("GPT 4.5, экран 1920x1080", Ru, "GPT четыре точка пять, экран тысяча девятьсот двадцать на тысяча восемьдесят"), ("открыто 1 окно, 21 сообщение", Ru, "открыто одно окно, двадцать одно сообщение"), ("осталось 5–10 минут, до 5–10 минут", Ru, "осталось пять–десять минут, до пяти–десяти минут"),
            ("з 1 000 до 2 500, до 15:30", Ru, "з тысяча до двух тысяч пятисот, до пятнадцати тридцати"), ("до 0,5%", Ru, "до нуля целых пяти десятых процента"), ("2026-12-23", Ru, "двадцать третьего декабря две тысячи двадцать шестого года"),
            ("о 9:05, до 15:30, 23 грудня 2026 р.", Uk, "о дев'ятій нуль п'ять, до п'ятнадцятої тридцять, двадцять третього грудня дві тисячі двадцять шостого року"), ("до 5 хв, у 2026 році, від 200 файлів, 1 повідомлення", Uk, "до п'яти хвилин, у дві тисячі двадцять шостому році, від двохсот файлів, одне повідомлення"),
            ("21st of December 2026, in 1999", En, "twenty first of December twenty twenty six, in nineteen ninety nine"),
        ] { assert_eq!(text(a, l), b); }
    }
    #[test]
    fn any_cut_is_safe() {
        let s: Vec<char> = "12:3 1.2.3. 5,% $ $9, 99999999999999999999 1 234 567 т. д. Ctrl+ 3 км/ч 31.12.99 0,001 −5 🎉№".chars().collect();
        for l in [Ru, Uk, En] { for a in 0..s.len() { for b in a..=s.len() { text(&s[a..b].iter().collect::<String>(), l); } } }
    }
}
