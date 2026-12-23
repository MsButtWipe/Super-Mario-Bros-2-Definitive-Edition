using Godot;
using System;
using System.Collections.Generic;

namespace Smb2Godot;

/// <summary>The menu's page for updates, under Extras.</summary>
public partial class MenuOverlay
{
    private Updater Updates => _main.Updates;
    private bool _updateReady; // downloaded, and now it is up to the player

    /// <summary>Points the way to what needs attention.</summary>
    private string Mark(string label, bool also = false) => Updates.Available || also ? label + " !" : label;

    private void OpenUpdates()
    {
        _updateReady = false;
        GoTo(Page.Updates);
        _ = Updates.Check(!Updates.Available);
    }

    /// <summary>The updater found something, maybe while a page that shows it is open.</summary>
    public void RefreshUpdates()
    {
        if (IsOpen && _page is Page.Title or Page.Extras or Page.Updates)
        {
            var selected = _selected;
            GoTo(_page);
            _selected = Math.Min(selected, _items.Count - 1);
        }
    }

    private List<MenuItem> UpdateItems()
    {
        var items = new List<MenuItem>();

        if (_updateReady && Updates.OnMac)
        {
            items.Add(Item("QUIT GAME", () => GetTree().Quit()));
        }
        else if (_updateReady)
        {
            items.Add(Item("INSTALL", () => Updates.Offer()));
            items.Add(Item("USE THE BROWSER INSTEAD", Updates.OpenInBrowser));
        }
        else if (Updates.Available && !Updates.CanInstall && !Updates.CanDownload)
        {
            items.Add(Item("OPEN THE DOWNLOAD", Updates.OpenPage));
        }
        else if (Updates.Available)
        {
            items.Add(Item(Updates.CanInstall ? "DOWNLOAD AND INSTALL" : "DOWNLOAD", Download));
        }
        else if (Updates.Now != Updater.State.Checking)
        {
            items.Add(Item("CHECK AGAIN", () => _ = Updates.Check(true)));
        }

        items.Add(Item("BACK", Back));
        return items;
    }

    private async void Download()
    {
        _settings.Save(); // the new version reads them right away
        _waiting = true;
        var done = await Updates.Install();
        _waiting = false;

        _updateReady = done && !Updates.CanInstall;

        if (done && !_updateReady)
        {
            GetTree().Quit();
            return;
        }

        if (IsOpen && _page == Page.Updates)
        {
            GoTo(Page.Updates);
        }
    }

    private void DrawUpdates()
    {
        DrawPanel(Panel);
        DrawCentered("UPDATES", 30, SelectedColor);

        var text = Updates.Downloading ? $"DOWNLOADING {Updates.Percent}%" + (Updates.CanInstall ? "\n\nTHE GAME RESTARTS WHEN\nIT IS DONE." : "")
            : _updateReady && Updates.OnMac ? "THE UPDATE IS OPEN IN\nFINDER. CLOSE THE GAME,\nTHEN DRAG THE NEW VERSION\nTO APPLICATIONS."
            : _updateReady ? "ANDROID ASKS WHETHER TO\nUPDATE THE GAME. IF IT ASKS\nFOR PERMISSION FIRST, ALLOW\nTHIS GAME TO INSTALL APPS,\nTHEN COME BACK AND CHOOSE\nINSTALL."
            : Updates.Now switch
            {
                Updater.State.Available => $"VERSION {Updates.NewVersion} IS OUT.\nYOU HAVE {Updater.Version}." + (Updates.CanInstall ? "\n\nTHE GAME RESTARTS WITH IT.\nYOUR SAVES AND SETTINGS\nSTAY." : Updates.CanDownload ? "\n\nYOUR SAVES AND SETTINGS\nSTAY." : "\n\nGET IT FROM THE GAME'S\nPAGE ON GITHUB."),
                Updater.State.Latest => $"YOU HAVE THE NEWEST\nVERSION, {Updater.Version}.",
                Updater.State.None => $"THERE ARE NO PUBLIC\nRELEASES ON GITHUB YET.\nYOU HAVE {Updater.Version}.",
                Updater.State.Limit => "GITHUB IS GETTING TOO MANY\nREQUESTS FROM THIS NETWORK.\nTRY AGAIN IN AN HOUR.",
                Updater.State.Offline => "GITHUB CAN'T BE REACHED\nRIGHT NOW.",
                _ => "LOOKING FOR UPDATES...",
            };
        DrawLines(text, 60, TextColor);

        var error = Updates.LastError switch
        {
            "" => "",
            "download" => "THE DOWNLOAD FAILED.\nTRY AGAIN.",
            "checksum" => "THE DOWNLOAD WAS DAMAGED,\nSO IT WAS NOT USED.\nTRY AGAIN.",
            "start" => "THE NEW VERSION DID NOT\nSTART. NOTHING CHANGED.",
            _ => "THE UPDATE COULDN'T BE\nSAVED IN THE GAME'S\nFOLDER.",
        };
        DrawLines(error, 188, new Color("ff8170"));

        if (!Updates.Downloading)
        {
            DrawList();
        }
    }
}
