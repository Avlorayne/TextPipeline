using System;
using System.Collections.Generic;

namespace TextPipeline.Editor
{
    public readonly struct PrettyLinePosition : IEquatable<PrettyLinePosition>
    {
        /// <summary>1-based line number in Pretty text.</summary>
        public int Line { get; }

        /// <summary>1-based UTF-16 column number in Pretty text.</summary>
        public int Column { get; }

        /// <summary>0-based UTF-16 character offset in Pretty text.</summary>
        public int Offset { get; }

        public PrettyLinePosition(int line, int column, int offset)
        {
            Line = line;
            Column = column;
            Offset = offset;
        }

        public bool Equals(PrettyLinePosition other) =>
            Line == other.Line && Column == other.Column && Offset == other.Offset;

        public override bool Equals(object obj) => obj is PrettyLinePosition other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Line, Column, Offset);
        public override string ToString() => $"Ln {Line}, Col {Column}";
    }

    public readonly struct PrettySpan : IEquatable<PrettySpan>
    {
        public int StartOffset { get; }
        public int EndOffset { get; }
        public int Length => EndOffset - StartOffset;
        public PrettyLinePosition Start { get; }
        public PrettyLinePosition End { get; }

        public PrettySpan(PrettyLinePosition start, PrettyLinePosition end)
        {
            Start = start;
            End = end;
            StartOffset = start.Offset;
            EndOffset = end.Offset;
        }

        public bool Equals(PrettySpan other) => Start.Equals(other.Start) && End.Equals(other.End);
        public override bool Equals(object obj) => obj is PrettySpan other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Start, End);
        public override string ToString() => $"[{StartOffset},{EndOffset}) ({Start})";
    }

    /// <summary>
    /// Bidirectional UTF-16 offset and line/column mapper between Pretty-Printed authoring text and Canonical Raw text.
    /// </summary>
    public sealed class PrettyRawSourceMap
    {
        internal readonly struct Segment
        {
            public readonly int RawStart;
            public readonly int RawLength;
            public readonly int PrettyStart;
            public readonly int PrettyLength;
            public readonly bool IsOneToOne;

            public int RawEnd => RawStart + RawLength;
            public int PrettyEnd => PrettyStart + PrettyLength;

            public Segment(int rawStart, int rawLength, int prettyStart, int prettyLength, bool isOneToOne)
            {
                RawStart = rawStart;
                RawLength = rawLength;
                PrettyStart = prettyStart;
                PrettyLength = prettyLength;
                IsOneToOne = isOneToOne;
            }
        }

        private readonly Segment[] _segments;
        private readonly int[] _prettyLineStarts;

        public string PrettyText { get; }
        public string RawText { get; }
        public int PrettyLineCount => _prettyLineStarts.Length;

        internal PrettyRawSourceMap(string prettyText, string rawText, List<Segment> segments)
        {
            PrettyText = prettyText ?? string.Empty;
            RawText = rawText ?? string.Empty;
            _segments = segments == null || segments.Count == 0 ? Array.Empty<Segment>() : segments.ToArray();
            _prettyLineStarts = ComputeLineStarts(PrettyText);
        }

        public PrettyLinePosition GetPrettyLinePosition(int prettyOffset)
        {
            int clamped = Math.Clamp(prettyOffset, 0, PrettyText.Length);
            int lo = 0;
            int hi = _prettyLineStarts.Length - 1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (_prettyLineStarts[mid] <= clamped) lo = mid + 1;
                else hi = mid - 1;
            }

            int lineIndex = Math.Max(0, lo - 1);
            int column = clamped - _prettyLineStarts[lineIndex] + 1;
            return new PrettyLinePosition(lineIndex + 1, column, clamped);
        }

        public PrettySpan CreatePrettySpan(int prettyStart, int prettyEnd)
        {
            int s = Math.Clamp(prettyStart, 0, PrettyText.Length);
            int e = Math.Clamp(prettyEnd, s, PrettyText.Length);
            return new PrettySpan(GetPrettyLinePosition(s), GetPrettyLinePosition(e));
        }

        public int RawToPrettyOffset(int rawOffset)
        {
            if (_segments.Length == 0) return 0;
            if (rawOffset <= 0) return _segments[0].PrettyStart;
            if (rawOffset >= RawText.Length) return _segments[_segments.Length - 1].PrettyEnd;

            int index = FindSegmentIndexForRawOffset(rawOffset);
            ref readonly var seg = ref _segments[index];
            if (seg.IsOneToOne)
                return seg.PrettyStart + (rawOffset - seg.RawStart);
            return seg.PrettyStart;
        }

        public PrettySpan RawToPrettySpan(int rawStart, int rawEnd)
        {
            if (_segments.Length == 0)
            {
                var zero = GetPrettyLinePosition(0);
                return new PrettySpan(zero, zero);
            }

            int clampedStart = Math.Clamp(rawStart, 0, RawText.Length);
            int clampedEnd = Math.Clamp(rawEnd, clampedStart, RawText.Length);

            if (clampedStart == clampedEnd)
            {
                int prettyPoint = RawToPrettyOffset(clampedStart);
                var pos = GetPrettyLinePosition(prettyPoint);
                return new PrettySpan(pos, pos);
            }

            int startSegIdx = FindSegmentIndexForRawOffset(clampedStart);
            ref readonly var startSeg = ref _segments[startSegIdx];
            int prettyStart = startSeg.IsOneToOne
                ? startSeg.PrettyStart + (clampedStart - startSeg.RawStart)
                : startSeg.PrettyStart;

            int lastRawChar = clampedEnd - 1;
            int endSegIdx = FindSegmentIndexForRawOffset(lastRawChar);
            ref readonly var endSeg = ref _segments[endSegIdx];
            int prettyEnd = endSeg.IsOneToOne
                ? endSeg.PrettyStart + (lastRawChar - endSeg.RawStart) + 1
                : endSeg.PrettyEnd;

            return CreatePrettySpan(prettyStart, prettyEnd);
        }

        private int FindSegmentIndexForRawOffset(int rawOffset)
        {
            int lo = 0;
            int hi = _segments.Length - 1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                ref readonly var seg = ref _segments[mid];
                if (rawOffset < seg.RawStart)
                    hi = mid - 1;
                else if (rawOffset >= seg.RawEnd)
                    lo = mid + 1;
                else
                    return mid;
            }
            return Math.Clamp(lo, 0, _segments.Length - 1);
        }

        private static int[] ComputeLineStarts(string text)
        {
            var starts = new List<int> { 0 };
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\r')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\n')
                        i++;
                    starts.Add(i + 1);
                }
                else if (text[i] == '\n')
                {
                    starts.Add(i + 1);
                }
            }
            return starts.ToArray();
        }
    }
}
