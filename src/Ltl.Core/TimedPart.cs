using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Ltl
{
    // The timed part of a run by the clock, from <run>-timed.txt: is this moment inside it? Everything that lines the game's log
    // up with the timing asks here. A flight through several places loads between two of them: that is not timed.
    public sealed class TimedPart
    {
        readonly string[] lines;
        public readonly DateTime? Start; public readonly double Seconds;   // (Seconds: the whole length, with what lies between two places)
        public DateTime? End => Start?.AddSeconds(Seconds);

        public TimedPart(IEnumerable<string> timed, double usual = 30)
        {
            lines = (timed ?? new string[0]).ToArray(); if (Moment(U.Key(lines, "start_utc")) is DateTime at) Start = at;
            Seconds = U.TryD(U.Key(lines, "seconds"), out var s) && s > 0 ? s : usual;
        }
        public static TimedPart Of(string label) => new TimedPart(U.Lines(Lab.R(label + "-timed.txt")));

        // The time a line of the game's log begins with ("2026-12-24T17:00:03.120Z INFO ..."), or null.
        public static DateTime? Moment(string line)
        {
            if (line == null || line.Length < 19 || line[4] != '-' || line[10] != 'T') return null; int end = line.IndexOf(' ');
            return DateTime.TryParse(end < 0 ? line : line.Substring(0, end), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? t : (DateTime?)null;
        }

        // A moment in the timed part's own seconds (as its frames are numbered, what lies between two places left out); null: it is
        // not in it. slack: this many seconds before and after count too.
        public double? At(DateTime? utc, double slack = 0)
        {
            if (Start == null || utc == null) return null; double s = (utc.Value - Start.Value).TotalSeconds;
            return s < -slack || s > Seconds + slack ? null : FlightTrim.Flown(lines, s);
        }
        public bool Has(DateTime? utc, double slack = 0) => At(utc, slack) != null;
    }
}
