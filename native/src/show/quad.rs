//! Четыре числа за одну операцию. SSE2 есть на любом процессоре, где вообще запускается Windows 10.

#[cfg(target_arch = "x86")]
use std::arch::x86::*;
#[cfg(target_arch = "x86_64")]
use std::arch::x86_64::*;
use std::ops::{Add, Mul, Sub};

#[cfg(any(target_arch = "x86", target_arch = "x86_64"))]
mod how {
    use super::*;
    #[derive(Clone, Copy)]
    pub struct Q(__m128);
    // SAFETY: всё ниже — SSE/SSE2, они входят в базовый набор x86-сборок Windows
    impl Q {
        #[inline(always)]
        pub fn of(v: &[f32; 4]) -> Q { Q(unsafe { _mm_loadu_ps(v.as_ptr()) }) }
        #[inline(always)]
        pub fn all(v: f32) -> Q { Q(unsafe { _mm_set1_ps(v) }) }
        #[inline(always)]
        pub fn put(self, to: &mut [f32; 4]) { unsafe { _mm_storeu_ps(to.as_mut_ptr(), self.0) } }
        #[inline(always)]
        pub fn min(self, o: Q) -> Q { Q(unsafe { _mm_min_ps(self.0, o.0) }) }
        #[inline(always)]
        pub fn max(self, o: Q) -> Q { Q(unsafe { _mm_max_ps(self.0, o.0) }) }
        #[inline(always)]
        pub fn sqrt(self) -> Q { Q(unsafe { _mm_sqrt_ps(self.0) }) }
        /// Числа меньше `than` — в ноль.
        #[inline(always)]
        pub fn drop_below(self, than: Q) -> Q { Q(unsafe { _mm_and_ps(self.0, _mm_cmpge_ps(self.0, than.0)) }) }
        /// Хоть одно больше нуля.
        #[inline(always)]
        pub fn any(self) -> bool { unsafe { _mm_movemask_ps(_mm_cmpgt_ps(self.0, _mm_setzero_ps())) != 0 } }
        /// [r, g, b, a] от 0 до 1 → пиксель BGRA.
        #[inline(always)]
        pub fn pixel(self) -> u32 {
            unsafe {
                let v = _mm_shuffle_ps::<0b11_00_01_10>(self.0, self.0);
                let v = _mm_cvttps_epi32(_mm_add_ps(_mm_mul_ps(v, _mm_set1_ps(255.0)), _mm_set1_ps(0.5)));
                let v = _mm_packs_epi32(v, v);
                _mm_cvtsi128_si32(_mm_packus_epi16(v, v)) as u32
            }
        }
    }
    impl Add for Q { type Output = Q; #[inline(always)] fn add(self, o: Q) -> Q { Q(unsafe { _mm_add_ps(self.0, o.0) }) } }
    impl Sub for Q { type Output = Q; #[inline(always)] fn sub(self, o: Q) -> Q { Q(unsafe { _mm_sub_ps(self.0, o.0) }) } }
    impl Mul for Q { type Output = Q; #[inline(always)] fn mul(self, o: Q) -> Q { Q(unsafe { _mm_mul_ps(self.0, o.0) }) } }
}

#[cfg(not(any(target_arch = "x86", target_arch = "x86_64")))]
mod how {
    use super::*;
    #[derive(Clone, Copy)]
    pub struct Q([f32; 4]);
    impl Q {
        fn each(self, o: Q, f: impl Fn(f32, f32) -> f32) -> Q { Q(std::array::from_fn(|i| f(self.0[i], o.0[i]))) }
        pub fn of(v: &[f32; 4]) -> Q { Q(*v) }
        pub fn all(v: f32) -> Q { Q([v; 4]) }
        pub fn put(self, to: &mut [f32; 4]) { *to = self.0; }
        pub fn min(self, o: Q) -> Q { self.each(o, f32::min) }
        pub fn max(self, o: Q) -> Q { self.each(o, f32::max) }
        pub fn sqrt(self) -> Q { Q(self.0.map(f32::sqrt)) }
        pub fn drop_below(self, than: Q) -> Q { self.each(than, |a, b| if a >= b { a } else { 0.0 }) }
        pub fn any(self) -> bool { self.0.iter().any(|v| *v > 0.0) }
        pub fn pixel(self) -> u32 { let b = |i: usize| (self.0[i] * 255.0 + 0.5) as u32; b(3) << 24 | b(0) << 16 | b(1) << 8 | b(2) }
    }
    impl Add for Q { type Output = Q; fn add(self, o: Q) -> Q { self.each(o, |a, b| a + b) } }
    impl Sub for Q { type Output = Q; fn sub(self, o: Q) -> Q { self.each(o, |a, b| a - b) } }
    impl Mul for Q { type Output = Q; fn mul(self, o: Q) -> Q { self.each(o, |a, b| a * b) } }
}

pub use how::Q;

/// Между `a` и `b`.
#[inline(always)]
pub fn between(a: Q, b: Q, k: Q) -> Q { a + (b - a) * k }
