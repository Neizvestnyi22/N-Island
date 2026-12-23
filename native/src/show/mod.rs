//! Визуализатор: сцены, которые помнят прошлый кадр. Свет копится в картинке с запасом яркости (HDR),
//! поэтому пересечения горят, а не выгорают в плоское пятно; ореол и перевод в 8 бит — в самом конце.

mod crew;
mod pen;
mod quad;
mod shade;
mod bars;
mod waves;
mod sparks;
mod shapes;
mod space;
mod scenes;

use pen::Hist;
pub use pen::G;

/// Что меняется от кадра к кадру: настройки и то, что слышно.
#[derive(Clone, Copy)]
#[repr(C)]
pub struct Cue {
    pub kind: i32,
    pub beat: i32,
    /// Палитра «цвет обложки»: у некоторых сцен тогда свои настоящие цвета (огонь, светодиоды).
    pub own: i32,
    /// Длина следа 0…100; 50 — как задумано.
    pub trail: i32,
    pub time: f32,
    pub dt: f32,
    pub level: f32,
    /// Секунд с последнего удара.
    pub since: f32,
    pub density: f32,
    pub punch: f32,
    pub glow: f32,
    pub pad: f32,
}

/// Память сцены между кадрами. Каждая берёт отсюда, что ей нужно; при смене сцены всё стирается.
#[derive(Default)]
pub struct Mem {
    pub parts: Vec<Part>,
    pub more: Vec<Part>,
    pub hist: Hist,
    pub a: Vec<f32>,
    pub b: Vec<f32>,
    pub clock: f32,
    pub turn: f32,
    pub n: i32,
}

/// Частица: место, скорость, возраст, размер, цвет, что-то своё.
#[derive(Clone, Copy, Default)]
pub struct Part {
    pub x: f32,
    pub y: f32,
    pub z: f32,
    pub vx: f32,
    pub vy: f32,
    pub life: f32,
    pub full: f32,
    pub size: f32,
    pub tone: f32,
    pub own: f32,
}

type Draw = fn(&mut G, &mut Mem);

enum How {
    /// Рисует перьями.
    Pen(Draw),
    /// Цвет каждой точки по формуле; второе число — сколько точек считать.
    Shade(shade::Dot, i32),
    /// Формула, а поверх — перья.
    Both(shade::Dot, i32, Draw),
}
use How::*;

#[rustfmt::skip]
const SCENES: &[(&str, How)] = &[
    // обычные
    ("bars", Pen(bars::bars)), ("barswave", Pen(bars::bars_wave)), ("scope", Pen(waves::scope)), ("leds", Pen(bars::leds)),
    ("ambience", Pen(waves::ambience)), ("alchemy", Pen(waves::alchemy)), ("tunnel", Pen(space::tunnel)), ("radial", Pen(bars::radial)),
    ("mirror", Pen(waves::mirror)), ("particles", Pen(sparks::particles)), ("spectrogram", Pen(bars::spectrogram)), ("neon", Pen(waves::neon)),
    ("blob", Shade(shade::blob, 60_000)),
    // ностальгия
    ("classic", Pen(bars::classic)), ("fire", Both(shade::fire, 52_000, sparks::coals)), ("stars", Pen(space::stars)), ("plasma", Shade(shade::plasma, 40_000)),
    ("vu", Pen(scenes::vu)), ("lissajous", Pen(waves::lissajous)), ("dotplane", Pen(space::dot_plane)), ("vortex", Pen(waves::vortex)),
    ("lightmusic", Pen(scenes::lamps)), ("matrix", Pen(scenes::matrix)), ("crt", Pen(waves::crt)), ("pixel", Pen(bars::pixel)), ("voice", Pen(waves::voice)),
    // современные
    ("orb", Shade(shade::plasma_ball, 60_000)), ("waveform", Pen(waves::waveform)), ("circwave", Pen(waves::rings)), ("galaxy", Pen(space::galaxy)),
    ("aurora", Shade(shade::aurora, 60_000)), ("ridges", Pen(waves::ridges)), ("synthwave", Pen(scenes::synthwave)), ("bubbles", Pen(sparks::bubbles)),
    ("ripples", Pen(scenes::ripples)), ("dna", Pen(space::dna)), ("lightning", Pen(scenes::lightning)), ("lava", Shade(shade::lava, 70_000)),
    ("kaleido", Shade(shade::kaleido, 60_000)), ("geometry", Pen(shapes::geometry)), ("fountain", Pen(sparks::fountain)), ("ecg", Pen(waves::ecg)),
    ("flower", Pen(shapes::flower)), ("hex", Pen(shapes::hex)),
    ("capsules", Pen(bars::capsules)), ("pulsering", Pen(shapes::pulse_ring)), ("sphere", Pen(space::sphere)), ("wire", Pen(space::wire)),
    ("starburst", Pen(sparks::starburst)), ("mesh", Shade(shade::mesh, 24_000)), ("smoke", Shade(shade::smoke, 45_000)), ("iso", Pen(bars::iso)),
    ("dotmatrix", Pen(bars::dot_matrix)), ("spiral", Pen(shapes::spiral)), ("laser", Pen(scenes::laser)), ("comets", Pen(sparks::comets)),
    ("cloth", Shade(shade::cloth, 60_000)), ("glitch", Pen(bars::glitch)), ("beatgrid", Pen(shapes::beat_grid)), ("orbits", Pen(shapes::orbits)), ("lines", Pen(waves::lines)),
    ("cube", Pen(space::cube)), ("torus", Pen(space::torus)), ("warp", Pen(space::warp)), ("gyro", Pen(space::gyro)), ("tube3d", Pen(space::tube)),
    ("bars3d", Pen(space::bars3d)), ("icosa", Pen(space::icosa)), ("waves3d", Pen(space::waves3d)), ("mandala", Pen(shapes::mandala)),
    ("fireworks", Pen(sparks::fireworks)), ("pianoroll", Pen(bars::piano_roll)), ("rainfall", Pen(sparks::rainfall)), ("radar", Pen(shapes::radar)),
    ("polygons", Pen(shapes::polygons)), ("bounce", Pen(sparks::bounce)), ("circlescope", Pen(waves::circle_scope)), ("constellation", Pen(sparks::constellation)),
    // 3.1
    ("glassorb", Shade(shade::glass_orb, 90_000)), ("silk", Shade(shade::silk, 40_000)), ("ink", Shade(shade::ink, 40_000)), ("chrome", Shade(shade::chrome, 70_000)),
    ("nebula", Shade(shade::nebula, 60_000)), ("caustics", Shade(shade::caustics, 34_000)), ("eclipse", Both(shade::eclipse, 90_000, sparks::prominences)),
    ("planet", Shade(shade::planet, 90_000)), ("portal", Both(shade::portal, 50_000, sparks::embers)), ("stained", Shade(shade::stained, 60_000)),
    ("liquidbars", Shade(shade::liquid_bars, 90_000)), ("prism", Shade(shade::prism, 90_000)), ("record", Shade(shade::record, 110_000)),
    ("halo", Shade(shade::halo, 60_000)), ("dunes", Shade(shade::dunes, 48_000)), ("bokeh", Shade(shade::bokeh, 34_000)),
    ("blackhole", Both(shade::black_hole, 70_000, space::far_stars)), ("city", Pen(scenes::city)), ("jelly", Pen(scenes::jelly)), ("flow", Pen(sparks::flow)),
    ("strings", Pen(waves::strings)), ("tree", Pen(shapes::tree)), ("ribbons", Pen(space::ribbons)), ("magnet", Pen(shapes::magnet)), ("dandelion", Pen(shapes::dandelion)),
];

pub fn find(name: &[u8]) -> i32 {
    SCENES.iter().position(|s| s.0.as_bytes() == name).map_or(-1, |i| i as i32)
}

#[derive(Default)]
pub struct Show {
    g: G,
    mem: Mem,
    kind: i32,
}

impl Show {
    pub fn new(seed: u32) -> Self {
        let mut show = Show { kind: -1, ..Default::default() };
        show.g.seed = seed | 1;
        show
    }

    pub fn frame(&mut self, out: &mut [u32], w: usize, h: usize, cue: &Cue, bands: &[f32], peaks: &[f32], wave: &[f32], lut: &[u32]) -> bool {
        let Some((_, how)) = usize::try_from(cue.kind).ok().and_then(|k| SCENES.get(k)) else { return false };
        if self.kind != cue.kind || self.g.w != w || self.g.h != h {
            self.kind = cue.kind;
            self.mem = Mem::default();
            self.g.size(w, h);
        }
        let g = &mut self.g;
        g.listen(cue, bands, peaks, wave, lut);
        match how {
            Pen(draw) => draw(g, &mut self.mem),
            Shade(dot, cap) => shade::paint(g, *dot, *cap),
            Both(dot, cap, draw) => {
                shade::paint(g, *dot, *cap);
                draw(g, &mut self.mem);
            }
        }
        g.finish(out, cue.glow.clamp(0.0, 1.0));
        true
    }
}

#[cfg(test)]
mod tests;
