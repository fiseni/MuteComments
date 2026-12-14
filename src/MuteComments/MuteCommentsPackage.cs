using Microsoft.VisualStudio;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Shell;
using System;
using System.ComponentModel.Design;
using System.Runtime.InteropServices;
using System.Threading;
using Task = System.Threading.Tasks.Task;

namespace MuteComments
{
    /// <summary>
    /// Hosts the toggle commands (one per comment kind, plus "all"). The editor parts (tagger, collapser) are MEF components and work
    /// without this package; it loads in the background at startup only so the menu check marks are right
    /// before a command is first used.
    /// </summary>
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    [Guid(PackageGuidString)]
    [ProvideMenuResource("Menus.ctmenu", 1)]
    [ProvideAutoLoad(VSConstants.UICONTEXT.ShellInitialized_string, PackageAutoLoadFlags.BackgroundLoad)]
    public sealed class MuteCommentsPackage : AsyncPackage
    {
        public const string PackageGuidString = "5d0c6a0e-8b7f-4b63-9a3e-2f7d1c9e4a51";
        private static readonly Guid _commandSet = new("b3f1e9a4-6c2d-4e58-8f0a-7d4b2c6e1f93");

        // Must match the IDSymbols in MuteCommentsPackage.vsct.
        private const int ToggleDocCommentsCommandId = 0x0100;
        private const int ToggleLineCommentsCommandId = 0x0101;
        private const int ToggleBlockCommentsCommandId = 0x0102;
        private const int ToggleAllCommentsCommandId = 0x0103;

        protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

            if (await GetServiceAsync(typeof(SComponentModel)) is not IComponentModel componentModel)
                return;
            if (await GetServiceAsync(typeof(IMenuCommandService)) is not OleMenuCommandService commands)
                return;

            var settings = componentModel.GetService<MuteCommentsSettings>();
            settings.EnsureLoaded();

            AddToggle(commands, settings, ToggleDocCommentsCommandId, CommentKind.Doc);
            AddToggle(commands, settings, ToggleLineCommentsCommandId, CommentKind.Line);
            AddToggle(commands, settings, ToggleBlockCommentsCommandId, CommentKind.Block);

            var toggleAll = new OleMenuCommand(
                (s, e) =>
                {
                    ThreadHelper.ThrowIfNotOnUIThread();
                    settings.ToggleAll();
                },
                new CommandID(_commandSet, ToggleAllCommentsCommandId));
            toggleAll.BeforeQueryStatus += (s, e) => toggleAll.Checked = settings.AllHidden;
            commands.AddCommand(toggleAll);
        }

        private static void AddToggle(OleMenuCommandService commands, MuteCommentsSettings settings, int commandId, CommentKind kind)
        {
            var command = new OleMenuCommand(
                (s, e) =>
                {
                    ThreadHelper.ThrowIfNotOnUIThread();
                    settings.Toggle(kind);
                },
                new CommandID(_commandSet, commandId));

            command.BeforeQueryStatus += (s, e) => command.Checked = settings.IsHidden(kind);
            commands.AddCommand(command);
        }
    }
}
