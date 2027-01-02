//! How long the game's own update of a frame takes: the steps that run one after another on its main thread (people, cars, physics,
//! scripts) before a frame can be drawn. Somewhere in it the game waits until the frame before is drawn. It writes down itself when its
//! update began, how long it took, and when that wait began and ended: the update without the wait is its work. Only read, once a frame.
//! Where the wait is short the update holds the fps back, where it is long the drawing does (its thread or the card: the frame timer tells
//! which). What a build sleeps between two updates (a limiter, Reflex) is told by itself. A wait for the card by a build's own drawing
//! code inside the update can't be seen from here and counts as work.

unsafe extern "C" {
    fn ltl_waited(out: *mut [i64; 8]) -> i32;
}

/// What the game has written down, in ticks of its clock.
#[derive(Clone, Copy, PartialEq, Debug)]
pub(super) struct Times {
    /// When the last wait began and ended.
    pub(super) waited: [i64; 2],
    /// Which of `updates` is the one now running: when it began. The others, done: how long they took.
    pub(super) which: usize,
    pub(super) updates: [i64; 5],
}

/// None: not known in this game.
pub(super) fn times() -> Option<Times> {
    let mut at = [0; 8];
    let [began, ended, which, updates @ ..] = (unsafe { ltl_waited(&mut at) } != 0).then_some(at)?;
    Some(Times { waited: [began, ended], which: which as usize, updates })
}

/// Updates this long are loading or a pause.
const LONGEST_MS: f64 = 500.0;

/// The frames of one zone.
#[derive(Default)]
pub(super) struct Chain {
    /// The update seen last: when it began, and where its time is.
    last: Option<(i64, usize)>,
    /// Of each frame, in ticks: the work, the wait, and what lies between this update and the next.
    frames: Vec<[i64; 3]>,
    /// The ticks and the milliseconds of these frames: what a tick is, whatever clock the build gives the game.
    ticks: i64,
    ms: f64,
    since_ms: f64,
    /// Frames that were not seen one by one, and so are left out.
    missed: usize,
    /// Frames whose update is only known up to the wait's end: the game counted on in between and wrote its time somewhere else.
    cut: usize,
}

impl Chain {
    /// Once a frame, from within the game's update: its times, and how long the frame was by our clock.
    pub(super) fn step(&mut self, now: Option<Times>, frame_ms: f32) {
        let Some(Times { waited: [began, ended], which, updates }) = now else { return };
        let begun = updates[which];
        let Some((from, its)) = self.last.replace((begun, which)) else { return };
        self.since_ms += f64::from(frame_ms);
        if begun == from {
            return;
        }
        if which != (its + 1) % 5 || !(0 < from && from <= began && began <= ended && ended <= begun) {
            self.missed += 1;
            self.since_ms = 0.0;
            return;
        }
        let mut took = updates[its];
        if !(ended - from..=begun - from).contains(&took) {
            took = ended - from;
            self.cut += 1;
        }
        self.ticks += begun - from;
        self.ms += std::mem::take(&mut self.since_ms);
        self.frames.push([took - (ended - began), ended - began, begun - from - took]);
    }

    /// Why there is no line.
    pub(super) fn why_not(&self) -> String {
        match times() {
            None => "its places were not found in this build".into(),
            Some(at) => format!("{} frames seen, {} left out, the game's times are now {at:?}", self.frames.len(), self.missed),
        }
    }

    /// The zone's line; none: nothing known, or too little of it.
    pub(super) fn said(&self) -> Option<String> {
        if self.ticks <= 0 || self.missed * 20 > self.frames.len() {
            return None;
        }
        let tick = self.ms / self.ticks as f64;
        let frames: Vec<_> = self.frames.iter().filter(|[work, wait, _]| ((work + wait) as f64 * tick) < LONGEST_MS).collect();
        if frames.len() < 30 {
            return None;
        }
        let middle = |which: usize| {
            let mut all: Vec<i64> = frames.iter().map(|f| f[which]).collect();
            all.sort_unstable();
            all[all.len() / 2] as f64 * tick
        };
        let average = |which: usize| frames.iter().map(|f| f[which]).sum::<i64>() as f64 * tick / frames.len() as f64;
        Some(format!(
            "update {:.2} ms average, {:.2} ms median; waits {:.2} ms average, {:.2} ms median for the drawing; {:.2} ms average between two updates; {} frames, {} left out, {} known up to the wait only",
            average(0), middle(0), average(1), middle(1), average(2), frames.len(), self.missed + self.frames.len() - frames.len(), self.cut
        ))
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const MS: i64 = 10_000;

    /// `n` frames of 20 ms: 12 ms of work, 5 of waiting, 1 more of work, 2 between two updates. `kept`: the game writes down what an update took.
    fn flown(n: i64, kept: bool) -> Chain {
        let mut c = Chain::default();
        for i in 1..=n {
            c.step(Some(at(i, kept)), 20.0);
        }
        c
    }

    fn at(i: i64, kept: bool) -> Times {
        let (begun, which) = (i * 20 * MS, (i % 5) as usize);
        let mut updates = [if kept { 18 * MS } else { -7 }; 5];
        updates[which] = begun;
        Times { waited: [begun - 8 * MS, begun - 3 * MS], which, updates }
    }

    #[test]
    fn the_wait_and_a_sleep_between_two_updates_are_no_work() {
        assert_eq!(
            flown(101, true).said().unwrap(),
            "update 13.00 ms average, 13.00 ms median; waits 5.00 ms average, 5.00 ms median for the drawing; 2.00 ms average between two updates; 100 frames, 0 left out, 0 known up to the wait only"
        );
        let cut = flown(101, false).said().unwrap();
        assert!(cut.starts_with("update 12.00 ms average") && cut.ends_with("100 known up to the wait only"), "{cut}");
    }

    #[test]
    fn a_frame_is_counted_once_and_an_unknown_game_says_nothing() {
        let mut c = flown(101, true);
        c.step(Some(at(101, true)), 0.0);
        assert!(c.said().unwrap().contains("; 100 frames, 0 left out"));
        let mut none = Chain::default();
        (0..100).for_each(|_| none.step(None, 20.0));
        assert_eq!(none.said(), None);
        assert_eq!(flown(10, true).said(), None);
    }

    #[test]
    fn two_frames_seen_as_one_are_left_out() {
        let mut c = flown(101, true);
        c.step(Some(at(103, true)), 40.0);
        assert!(c.said().unwrap().contains("; 100 frames, 1 left out, 0 known"));
    }

    #[test]
    fn loading_is_left_out() {
        let mut c = flown(101, true);
        let mut long = at(202, true);
        long.waited = [150 * 20 * MS, 151 * 20 * MS];
        long.updates[1] = 99 * 20 * MS;
        c.step(Some(long), 101.0 * 20.0);
        let said = c.said().unwrap();
        assert!(said.starts_with("update 13.00 ms average") && said.contains("; 100 frames, 1 left out"), "{said}");
    }
}
