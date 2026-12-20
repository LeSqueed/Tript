// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using System.Text.Json.Nodes;
using Tript.Desktop.Settings;

namespace Tript.Desktop.ViewModels.Settings;

// One settings tab. A page lives while its tab shows, like the web's mounted page component: drafts,
// open disclosures and dialogs start fresh each time the tab is opened.
internal abstract class SettingsPageViewModel : ViewModelBase, IDisposable
{
    private ConfirmDialogViewModel? _confirmation;

    protected SettingsPageViewModel(SettingsController controller, string page)
    {
        Controller = controller;
        PageName = page;
        Controller.Changed += OnChanged;
    }

    public SettingsController Controller { get; }

    public string PageName { get; }

    public PlatformCaps Capabilities => Controller.Capabilities;

    // The page's open ConfirmDialog, shown over Settings.
    public ConfirmDialogViewModel? Confirmation
    {
        get => _confirmation;
        protected set => SetProperty(ref _confirmation, value);
    }

    protected JsonObject Page(string name) => Controller.Page(name);

    protected string Update(JsonObject patch) => Controller.Update(PageName, patch);

    protected string Update(string page, JsonObject patch) => Controller.Update(page, patch);

    // Called once from the subclass constructor, then after every push.
    protected abstract void Refresh(bool external);

    // Host messages the page listens to while it is open.
    public virtual void OnMessage(string method, JsonElement content)
    {
    }

    // Every binding reads straight from the settings, so one notification refreshes them all.
    protected void NotifyAll() => OnPropertyChanged(string.Empty);

    private void OnChanged(bool external) => Refresh(external);

    public virtual void Dispose()
    {
        Controller.Changed -= OnChanged;
    }
}
