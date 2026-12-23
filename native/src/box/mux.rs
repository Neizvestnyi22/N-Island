//! Канал между приложением и Linux: много независимых потоков поверх одного провода, у каждого свой запас места.
//! Этот же файл собирается и внутри Linux — обе стороны говорят на одном языке.
//! Кадр: вид (1 байт), номер потока (4), длина (4), данные.

pub const OPEN: u8 = 1; pub const DATA: u8 = 2; pub const CLOSE: u8 = 3; pub const ROOM: u8 = 4;
pub const HEAD: usize = 9;
/// Сколько байт можно отправить, пока другая сторона их не прочитала.
pub const WINDOW: usize = 256 * 1024;
pub const PIECE: usize = 16 * 1024;

pub fn frame(out: &mut Vec<u8>, kind: u8, id: u32, data: &[u8]) { out.push(kind); out.extend(id.to_le_bytes()); out.extend((data.len() as u32).to_le_bytes()); out.extend(data); }

/// Собирает кадры из кусков.
#[derive(Default)]
pub struct Reader { buf: Vec<u8>, at: usize }
impl Reader {
    pub fn push(&mut self, b: &[u8]) { if self.at > 1 << 16 { self.buf.drain(..self.at); self.at = 0; } self.buf.extend(b); }
    /// Следующий кадр. Err — на другой стороне говорят не по правилам.
    pub fn next(&mut self) -> Result<Option<(u8, u32, Vec<u8>)>, ()> {
        let b = &self.buf[self.at..];
        if b.len() < HEAD { return Ok(None); }
        let (id, len) = (u32::from_le_bytes([b[1], b[2], b[3], b[4]]), u32::from_le_bytes([b[5], b[6], b[7], b[8]]) as usize);
        if !(OPEN..=ROOM).contains(&b[0]) || len > PIECE { return Err(()); }
        if b.len() < HEAD + len { return Ok(None); }
        let r = (b[0], id, b[HEAD..HEAD + len].to_vec());
        self.at += HEAD + len;
        Ok(Some(r))
    }
}
