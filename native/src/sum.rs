//! Отпечаток файла (SHA-256) средствами Windows — для поиска одинаковых файлов.

use std::ptr::{null, null_mut};

#[link(name = "bcrypt")]
unsafe extern "system" {
    fn BCryptCreateHash(alg: *const u8, hash: *mut *mut u8, obj: *mut u8, obj_len: u32, secret: *const u8, secret_len: u32, flags: u32) -> i32;
    fn BCryptHashData(hash: *mut u8, data: *const u8, len: u32, flags: u32) -> i32;
    fn BCryptFinishHash(hash: *mut u8, out: *mut u8, len: u32, flags: u32) -> i32;
    fn BCryptDestroyHash(hash: *mut u8) -> i32;
}

/// Хеш средствами Windows: на новых процессорах он считается отдельными командами, своими силами вышло бы в разы медленнее.
pub struct Hash(*mut u8);

pub fn sha256() -> Option<Hash> {
    Hash::new(0x41)
}

// SAFETY: состояние хеша не привязано к потоку, а одновременно с ним работает только один — тот, у кого &mut
unsafe impl Send for Hash {}

impl Hash {
    /// `alg` — постоянные номера Windows 10+: 0x41 — SHA-256.
    fn new(alg: usize) -> Option<Hash> {
        let mut h = null_mut();
        // SAFETY: номер алгоритма постоянный, память под состояние Windows выделяет сама
        (unsafe { BCryptCreateHash(alg as *const u8, &mut h, null_mut(), 0, null(), 0, 0) } >= 0).then_some(Hash(h))
    }
    pub fn add(&mut self, data: &[u8]) -> bool {
        // SAFETY: длина — от живого среза, он не больше CHUNK
        unsafe { BCryptHashData(self.0, data.as_ptr(), data.len() as u32, 0) >= 0 }
    }
    pub fn done<const N: usize>(self) -> Option<[u8; N]> {
        let mut out = [0; N];
        // SAFETY: длина ответа совпадает с длиной хеша
        (unsafe { BCryptFinishHash(self.0, out.as_mut_ptr(), N as u32, 0) } >= 0).then_some(out)
    }
}

impl Drop for Hash {
    fn drop(&mut self) {
        // SAFETY: состояние создано нами и больше не нужно
        unsafe { BCryptDestroyHash(self.0) };
    }
}
