using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Tagging;
using Microsoft.VisualStudio.Utilities;
using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;

namespace MuteComments
{
    /// <summary>
    /// The outlining tag for one hidden comment. The collapser recognizes its own regions by this type.
    /// </summary>
    internal sealed class CommentRegionTag : IOutliningRegionTag
    {
        /// <summary>What is shown in place of the collapsed comment: a speech-balloon glyph.</summary>
        internal const string Marker = "\U0001F4AC";

        private readonly SnapshotSpan _comment;
        private readonly bool _isDelimited;
        private readonly bool _visualBasic;

        public CommentRegionTag(CommentKind kind, bool isDelimited, bool visualBasic, SnapshotSpan comment)
        {
            Kind = kind;
            _isDelimited = isDelimited;
            _visualBasic = visualBasic;
            _comment = comment;
        }

        public CommentKind Kind { get; }
        public bool IsDefaultCollapsed => true;
        public bool IsImplementation => false;
        public object CollapsedForm => Marker;

        // Read from the current snapshot: the outlining manager keeps a region (and this tag) alive
        // while the comment inside it is edited, so text captured at creation time would go stale.
        public object CollapsedHintForm
        {
            get
            {
                try
                {
                    ITextSnapshot current = _comment.Snapshot.TextBuffer.CurrentSnapshot;
                    string text = _comment.TranslateTo(current, SpanTrackingMode.EdgeInclusive).GetText();
                    string formatted = CommentFormatter.Format(text, Kind, _isDelimited, _visualBasic);
                    return formatted.Length > 0 ? formatted : text;   // e.g. an empty "//" or "/**/"
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }
    }

    /// <summary>
    /// The comment regions of one buffer, scanned once per snapshot and shared by every tagger and
    /// collapser on that buffer. Always holds all kinds; callers filter by what is switched on.
    /// </summary>
    internal sealed class CommentMap
    {
        // Far beyond any hand-written source file; generated monsters are simply left alone.
        private const int MaxScannedLength = 8 * 1024 * 1024;
        private static readonly List<ITagSpan<IOutliningRegionTag>> _noTags = [];

        private readonly object _gate = new();
        private char[] _scratch = new char[0];
        private ITextSnapshot _snapshot, _previousSnapshot;
        private List<ITagSpan<IOutliningRegionTag>> _tags, _previousTags;

        public static CommentMap For(ITextBuffer buffer) =>
            buffer.Properties.GetOrCreateSingletonProperty(typeof(CommentMap), () => new CommentMap());

        /// <summary>All comment regions of <paramref name="snapshot"/>, in document order, never overlapping.</summary>
        public List<ITagSpan<IOutliningRegionTag>> GetTags(ITextSnapshot snapshot)
        {
            lock (_gate)
            {
                if (TryGetCached(snapshot, out List<ITagSpan<IOutliningRegionTag>> tags))
                    return tags;

                tags = Scan(snapshot);

                // Keep the generation before as well: after an edit, each tagger compares old against new.
                // A request for some older snapshot is answered but must not displace the newer cache.
                if (_snapshot == null || snapshot.Version.VersionNumber > _snapshot.Version.VersionNumber)
                {
                    _previousSnapshot = _snapshot;
                    _previousTags = _tags;
                    _snapshot = snapshot;
                    _tags = tags;
                }
                return tags;
            }
        }

        public bool TryGetCached(ITextSnapshot snapshot, out List<ITagSpan<IOutliningRegionTag>> tags)
        {
            lock (_gate)
            {
                if (snapshot == _snapshot) { tags = _tags; return true; }
                if (snapshot == _previousSnapshot) { tags = _previousTags; return true; }
                tags = null;
                return false;
            }
        }

        private List<ITagSpan<IOutliningRegionTag>> Scan(ITextSnapshot snapshot)
        {
            int length = snapshot.Length;
            if (length == 0 || length > MaxScannedLength)
                return _noTags;

            if (_scratch.Length < length)
                _scratch = new char[Math.Max(length, _scratch.Length * 2)];
            snapshot.CopyTo(0, _scratch, 0, length);

            bool visualBasic = snapshot.ContentType.IsOfType("Basic");
            List<CommentRegion> regions = CommentScanner.Scan(_scratch, length, visualBasic);

            var tags = new List<ITagSpan<IOutliningRegionTag>>(regions.Count);
            foreach (CommentRegion region in regions)
            {
                var comment = new SnapshotSpan(snapshot, Span.FromBounds(region.CommentStart, region.End));
                tags.Add(new TagSpan<IOutliningRegionTag>(
                    new SnapshotSpan(snapshot, Span.FromBounds(region.HiddenStart, region.End)),
                    new CommentRegionTag(region.Kind, region.IsDelimited, visualBasic, comment)));
            }
            return tags;
        }

        /// <summary>
        /// The region whose hidden span holds or touches <paramref name="position"/>, or null.
        /// </summary>
        public static ITagSpan<IOutliningRegionTag> Find(List<ITagSpan<IOutliningRegionTag>> tags, int position)
        {
            int low = 0, high = tags.Count - 1;
            while (low <= high)
            {
                int mid = (low + high) / 2;
                SnapshotSpan span = tags[mid].Span;
                if (position < span.Start.Position) high = mid - 1;
                else if (position > span.End.Position) low = mid + 1;
                else return tags[mid];
            }
            return null;
        }
    }

    internal sealed class CommentTagger : ITagger<IOutliningRegionTag>, IDisposable
    {
        private readonly ITextBuffer _buffer;
        private readonly CommentMap _map;
        private readonly MuteCommentsSettings _settings;

        public CommentTagger(ITextBuffer buffer, MuteCommentsSettings settings)
        {
            _buffer = buffer;
            _map = CommentMap.For(buffer);
            _settings = settings;
            _buffer.Changed += OnBufferChanged;
            _settings.Changed += OnSettingsChanged;
        }

        public event EventHandler<SnapshotSpanEventArgs> TagsChanged;

        public IEnumerable<ITagSpan<IOutliningRegionTag>> GetTags(NormalizedSnapshotSpanCollection spans)
        {
            if (spans.Count == 0 || !_settings.AnyHidden)
                yield break;

            foreach (ITagSpan<IOutliningRegionTag> tag in _map.GetTags(spans[0].Snapshot))
            {
                if (IsHidden(tag) && spans.IntersectsWith(tag.Span))
                    yield return tag;
            }
        }

        private bool IsHidden(ITagSpan<IOutliningRegionTag> tag) => _settings.IsHidden(((CommentRegionTag)tag.Tag).Kind);

        private List<ITagSpan<IOutliningRegionTag>> HiddenTags(List<ITagSpan<IOutliningRegionTag>> all) =>
            _settings.AllHidden ? all : all.FindAll(IsHidden);

        /// <summary>
        /// Reports exactly the stretch of the buffer where the set of regions differs from what the
        /// outlining manager already tracks. Typing in code, or inside a comment, moves and resizes
        /// regions the same way the manager's own span tracking does, and so reports nothing.
        /// </summary>
        private void OnBufferChanged(object sender, TextContentChangedEventArgs e)
        {
            EventHandler<SnapshotSpanEventArgs> handler = TagsChanged;
            if (handler == null || !_settings.AnyHidden || e.Changes.Count == 0)
                return;

            ITextSnapshot after = e.After;
            if (!_map.TryGetCached(e.Before, out List<ITagSpan<IOutliningRegionTag>> beforeAll))
            {
                handler(this, new SnapshotSpanEventArgs(new SnapshotSpan(after, 0, after.Length)));
                return;
            }

            List<ITagSpan<IOutliningRegionTag>> before = HiddenTags(beforeAll);
            List<ITagSpan<IOutliningRegionTag>> now = HiddenTags(_map.GetTags(after));
            var mapper = new SpanMapper(e);

            int first = 0;
            int common = Math.Min(before.Count, now.Count);
            while (first < common && Same(mapper.Map(before[first].Span), before[first], now[first]))
                first++;
            if (first == before.Count && first == now.Count)
                return;

            int lastBefore = before.Count - 1, lastNow = now.Count - 1;
            while (lastBefore >= first && lastNow >= first && Same(mapper.Map(before[lastBefore].Span), before[lastBefore], now[lastNow]))
            {
                lastBefore--;
                lastNow--;
            }

            int start = int.MaxValue, end = int.MinValue;
            if (first <= lastBefore)
            {
                start = Math.Min(start, mapper.Map(before[first].Span).Start);
                end = Math.Max(end, mapper.Map(before[lastBefore].Span).End);
            }
            if (first <= lastNow)
            {
                start = Math.Min(start, now[first].Span.Start.Position);
                end = Math.Max(end, now[lastNow].Span.End.Position);
            }

            handler(this, new SnapshotSpanEventArgs(new SnapshotSpan(after, Span.FromBounds(start, end))));
        }

        private static bool Same(Span mappedBefore, ITagSpan<IOutliningRegionTag> before, ITagSpan<IOutliningRegionTag> now) =>
            mappedBefore == now.Span.Span && ((CommentRegionTag)before.Tag).Kind == ((CommentRegionTag)now.Tag).Kind;

        /// <summary>
        /// Carries a span of the old snapshot into the new one the way the outlining manager tracks its
        /// regions (edge-exclusive). Spans clear of the edit are shifted arithmetically; only the few that
        /// touch it pay for real tracking.
        /// </summary>
        private readonly struct SpanMapper
        {
            private readonly ITextSnapshot _before, _after;
            private readonly int _firstChangeStart, _lastChangeEnd, _delta;

            public SpanMapper(TextContentChangedEventArgs e)
            {
                _before = e.Before;
                _after = e.After;
                _firstChangeStart = e.Changes[0].OldPosition;
                _lastChangeEnd = e.Changes[e.Changes.Count - 1].OldEnd;
                _delta = e.After.Length - e.Before.Length;
            }

            public Span Map(SnapshotSpan span)
            {
                if (span.End.Position < _firstChangeStart)
                    return span.Span;
                if (span.Start.Position > _lastChangeEnd)
                    return new Span(span.Start.Position + _delta, span.Length);
                return _before.CreateTrackingSpan(span.Span, SpanTrackingMode.EdgeExclusive).GetSpan(_after).Span;
            }
        }

        private void OnSettingsChanged(object sender, EventArgs e)
        {
            ITextSnapshot snapshot = _buffer.CurrentSnapshot;
            TagsChanged?.Invoke(this, new SnapshotSpanEventArgs(new SnapshotSpan(snapshot, 0, snapshot.Length)));
        }

        public void Dispose()
        {
            _buffer.Changed -= OnBufferChanged;
            _settings.Changed -= OnSettingsChanged;
        }
    }

    [Export(typeof(ITaggerProvider))]
    [TagType(typeof(IOutliningRegionTag))]
    [ContentType("CSharp")]
    [ContentType("Basic")]
    internal sealed class CommentTaggerProvider : ITaggerProvider
    {
        [Import]
        internal MuteCommentsSettings Settings { get; set; }

        [Import]
        internal ITextDocumentFactoryService TextDocumentFactory { get; set; }

        public ITagger<T> CreateTagger<T>(ITextBuffer buffer) where T : ITag
        {
            // Only real file buffers. Generated/projected code (Razor, interactive windows, ...) has no
            // document of its own, and regions found there would not map cleanly onto what is shown.
            if (!TextDocumentFactory.TryGetTextDocument(buffer, out _))
                return null;

            return new CommentTagger(buffer, Settings) as ITagger<T>;
        }
    }
}
