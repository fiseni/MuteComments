using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Differencing;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Outlining;
using Microsoft.VisualStudio.Text.Tagging;
using Microsoft.VisualStudio.Utilities;
using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Diagnostics;
using System.Linq;

namespace MuteComments
{
    /// <summary>
    /// Keeps the comment regions of one view collapsed. A region is left open only while the caret is
    /// in it, or after the user expanded it by hand (until the caret has been in it and left again).
    /// This class never expands anything itself.
    /// </summary>
    internal sealed class CommentCollapser
    {
        private readonly IWpfTextView _view;
        private readonly IOutliningManager _outlining;
        private readonly MuteCommentsSettings _settings;
        private readonly CommentMap _map;

        /// <summary>Regions the user expanded on purpose; exempt from collapsing.</summary>
        private readonly List<ITrackingSpan> _pinned = [];

        /// <summary>The part of the buffer the scheduled pass has to look at; null when none is scheduled.</summary>
        private SnapshotSpan? _pendingSpan;
        private bool _pendingIncludesCaretRegion;

        public CommentCollapser(IWpfTextView view, IOutliningManager outlining, MuteCommentsSettings settings)
        {
            _view = view;
            _outlining = outlining;
            _settings = settings;
            _map = CommentMap.For(view.TextBuffer);

            _outlining.RegionsChanged += OnRegionsChanged;
            _outlining.RegionsExpanded += OnRegionsExpanded;
            _view.Caret.PositionChanged += OnCaretPositionChanged;
            _settings.Changed += OnSettingsChanged;
            _view.Closed += OnViewClosed;

            ScheduleEverything();
        }

        private void OnViewClosed(object sender, EventArgs e)
        {
            _outlining.RegionsChanged -= OnRegionsChanged;
            _outlining.RegionsExpanded -= OnRegionsExpanded;
            _view.Caret.PositionChanged -= OnCaretPositionChanged;
            _settings.Changed -= OnSettingsChanged;
            _view.Closed -= OnViewClosed;
        }

        private void OnSettingsChanged(object sender, EventArgs e)
        {
            _pinned.Clear();
            ScheduleEverything();
        }

        private void OnRegionsChanged(object sender, RegionsChangedEventArgs e) => Schedule(e.AffectedSpan);

        private void OnRegionsExpanded(object sender, RegionsExpandedEventArgs e)
        {
            try
            {
                ITextSnapshot snapshot = _view.TextBuffer.CurrentSnapshot;
                foreach (ICollapsible region in e.ExpandedRegions)
                {
                    // RemovalPending: the region is being replaced after an edit, not opened by the user.
                    if (!e.RemovalPending && region.Tag is CommentRegionTag)
                        _pinned.Add(region.Extent);

                    // Expanding an enclosing region (a class, a #region) can expose comments that are still open.
                    Schedule(region.Extent.GetSpan(snapshot));
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("MuteComments: " + ex);
            }
        }

        private void OnCaretPositionChanged(object sender, CaretPositionChangedEventArgs e)
        {
            try
            {
                if (!_settings.AnyHidden)
                    return;

                // Collapsing is only ever triggered by the caret leaving a comment, so anything else
                // (the overwhelmingly common case) costs one binary search.
                ITextSnapshot snapshot = _view.TextBuffer.CurrentSnapshot;
                SnapshotPoint oldPosition = e.OldPosition.BufferPosition.TranslateTo(snapshot, PointTrackingMode.Negative);
                SnapshotPoint newPosition = e.NewPosition.BufferPosition.TranslateTo(snapshot, PointTrackingMode.Negative);

                ITagSpan<IOutliningRegionTag> left = CommentMap.Find(_map.GetTags(snapshot), oldPosition.Position);
                if (left == null || Contains(left.Span, newPosition) || !_settings.IsHidden(((CommentRegionTag)left.Tag).Kind))
                    return;

                _pinned.RemoveAll(pin =>
                {
                    SnapshotSpan span = pin.GetSpan(snapshot);
                    return span.IsEmpty || (Contains(span, oldPosition) && !Contains(span, newPosition));
                });
                Schedule(left.Span);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("MuteComments: " + ex);
            }
        }

        /// <summary>
        /// A pass over the whole buffer that also collapses the comment the caret happens to be in.
        /// Used when a file opens and when a switch is flipped: there the caret is merely resting
        /// somewhere (typically at the very top, on a header comment), not editing.
        /// </summary>
        private void ScheduleEverything()
        {
            ITextSnapshot snapshot = _view.TextBuffer.CurrentSnapshot;
            _pendingIncludesCaretRegion = true;
            Schedule(new SnapshotSpan(snapshot, 0, snapshot.Length));
        }

        private void Schedule(SnapshotSpan span)
        {
            if (_view.IsClosed)
                return;

            if (_pendingSpan.HasValue)
            {
                _pendingSpan = Union(_pendingSpan.Value, span);
                return;
            }

            // Deferred: these events fire in the middle of edits and of the outlining manager's own
            // updates, where collapsing re-entrantly is not safe. Also coalesces bursts into one pass.
            _pendingSpan = span;
            _ = ThreadHelper.JoinableTaskFactory.StartOnIdle(Enforce, VsTaskRunContext.UIThreadBackgroundPriority);
        }

        private SnapshotSpan Union(SnapshotSpan a, SnapshotSpan b)
        {
            ITextSnapshot snapshot = _view.TextBuffer.CurrentSnapshot;
            a = a.TranslateTo(snapshot, SpanTrackingMode.EdgeInclusive);
            b = b.TranslateTo(snapshot, SpanTrackingMode.EdgeInclusive);
            return new SnapshotSpan(snapshot, Span.FromBounds(
                Math.Min(a.Start.Position, b.Start.Position),
                Math.Max(a.End.Position, b.End.Position)));
        }

        private void Enforce()
        {
            SnapshotSpan? pending = _pendingSpan;
            bool includeCaretRegion = _pendingIncludesCaretRegion;
            _pendingSpan = null;
            _pendingIncludesCaretRegion = false;

            try
            {
                if (pending == null || _view.IsClosed || !_settings.AnyHidden || !_outlining.Enabled)
                    return;

                ITextSnapshot snapshot = _view.TextBuffer.CurrentSnapshot;
                SnapshotSpan scope = pending.Value.TranslateTo(snapshot, SpanTrackingMode.EdgeInclusive);
                SnapshotPoint caret = _view.Caret.Position.BufferPosition.TranslateTo(snapshot, PointTrackingMode.Negative);
                var pinnedStarts = new HashSet<int>(_pinned.Select(pin => pin.GetStartPoint(snapshot).Position));

                _outlining.CollapseAll(
                    scope,
                    region =>
                    {
                        if (region.IsCollapsed || region.Tag is not CommentRegionTag)
                            return false;

                        SnapshotSpan extent = region.Extent.GetSpan(snapshot);
                        if (pinnedStarts.Contains(extent.Start.Position))
                            return false;
                        return includeCaretRegion || !Contains(extent, caret);
                    });
            }
            catch (Exception ex)
            {
                Debug.WriteLine("MuteComments: " + ex);
            }
        }

        /// <summary>Inclusive at both ends: a caret touching either edge of a comment counts as in it.</summary>
        private static bool Contains(SnapshotSpan span, SnapshotPoint point) =>
            point.Position >= span.Start.Position && point.Position <= span.End.Position;
    }

    [Export(typeof(IWpfTextViewCreationListener))]
    [ContentType("CSharp")]
    [ContentType("Basic")]
    [TextViewRole(PredefinedTextViewRoles.Structured)]
    internal sealed class CommentCollapserFactory : IWpfTextViewCreationListener
    {
        private static readonly string[] _diffViewRoles =
        {
            DifferenceViewerRoles.DiffTextViewRole,
            DifferenceViewerRoles.LeftViewTextViewRole,
            DifferenceViewerRoles.RightViewTextViewRole,
            DifferenceViewerRoles.InlineViewTextViewRole,
        };

        [Import]
        internal IOutliningManagerService OutliningManagerService { get; set; }

        [Import]
        internal MuteCommentsSettings Settings { get; set; }

        public void TextViewCreated(IWpfTextView textView)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            // Never hide text in a comparison: a collapsed comment there would hide the very changes being reviewed.
            // Exact role names only: since VS 2026 every ordinary document view also carries "UBIDIFF" roles.
            if (textView.Roles.ContainsAny(_diffViewRoles))
                return;

            IOutliningManager outlining = OutliningManagerService.GetOutliningManager(textView);
            if (outlining == null)
                return;

            Settings.EnsureLoaded();
            textView.Properties.GetOrCreateSingletonProperty(() => new CommentCollapser(textView, outlining, Settings));
        }
    }
}
