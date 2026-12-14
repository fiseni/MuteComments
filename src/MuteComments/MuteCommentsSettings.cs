using Microsoft.VisualStudio.Settings;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Settings;
using System;
using System.ComponentModel.Composition;
using System.Diagnostics;

namespace MuteComments
{
    /// <summary>
    /// One on/off switch per <see cref="CommentKind"/>, shared by all editor components and persisted
    /// in the user settings store.
    /// </summary>
    [Export]
    internal sealed class MuteCommentsSettings
    {
        private const string Collection = "MuteComments";

        // Indexed by CommentKind.
        private static readonly string[] _keys = { "HideDocComments", "HideLineComments", "HideBlockComments" };

        private readonly IServiceProvider _serviceProvider;
        private readonly bool[] _hidden = { true, true, true };
        private bool _loaded;

        [ImportingConstructor]
        public MuteCommentsSettings([Import(typeof(SVsServiceProvider))] IServiceProvider serviceProvider)
        {
            _serviceProvider = serviceProvider;
        }

        /// <summary>Raised on the UI thread whenever a switch changes.</summary>
        public event EventHandler Changed;

        // These are read from any thread; a momentarily stale answer is harmless because every change
        // is followed by Changed, which makes the readers ask again.
        public bool IsHidden(CommentKind kind) => _hidden[(int)kind];
        public bool AnyHidden => _hidden[0] || _hidden[1] || _hidden[2];
        public bool AllHidden => _hidden[0] && _hidden[1] && _hidden[2];

        public void Toggle(CommentKind kind)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            EnsureLoaded();
            _hidden[(int)kind] = !_hidden[(int)kind];
            Save(kind);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// The master switch: if every kind is already hidden, shows them all; otherwise hides them all.
        /// So from any mixed state, one press hides everything.
        /// </summary>
        public void ToggleAll()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            EnsureLoaded();
            bool hide = !AllHidden;
            for (int i = 0; i < _hidden.Length; i++)
            {
                if (_hidden[i] == hide)
                    continue;
                _hidden[i] = hide;
                Save((CommentKind)i);
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Reads the persisted values once. Until this runs, everything defaults to hidden.</summary>
        public void EnsureLoaded()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_loaded)
                return;
            _loaded = true;

            bool changed = false;
            try
            {
                var store = new ShellSettingsManager(_serviceProvider).GetReadOnlySettingsStore(SettingsScope.UserSettings);
                for (int i = 0; i < _keys.Length; i++)
                {
                    bool stored = store.GetBoolean(Collection, _keys[i], true);
                    changed |= stored != _hidden[i];
                    _hidden[i] = stored;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("MuteComments: could not read settings: " + ex);
            }

            if (changed)
                Changed?.Invoke(this, EventArgs.Empty);
        }

        private void Save(CommentKind kind)
        {
            try
            {
                var store = new ShellSettingsManager(_serviceProvider).GetWritableSettingsStore(SettingsScope.UserSettings);
                if (!store.CollectionExists(Collection))
                    store.CreateCollection(Collection);
                store.SetBoolean(Collection, _keys[(int)kind], _hidden[(int)kind]);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("MuteComments: could not save settings: " + ex);
            }
        }
    }
}
