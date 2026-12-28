using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>The menu's pages for what an account saves, and for the player's other devices.</summary>
public partial class MenuOverlay
{
    private string _deviceNote = "";
    private bool _deviceError, _sending;

    private ImportTransfer Transfer => _main.Transfer;

    private bool InAccount => _page is Page.Account or Page.AccountForm or Page.AccountCode or Page.Saves or Page.Mods or Page.Devices
        or Page.Linking or Page.Unlink or Page.Send;

    private void Say(string note, bool error = false) => (_deviceNote, _deviceError) = (note, error);

    private void OpenDevices()
    {
        Say("");
        GoTo(Page.Devices);
        _ = Transfer.Refresh();
    }

    // --- What to save --------------------------------------------------------

    private List<MenuItem> SaveItems()
    {
        var items = new List<MenuItem>();

        foreach (var (kind, label, _) in CloudSaves.Kinds)
        {
            void Change()
            {
                if (!Account.Busy)
                {
                    CloudSaves.Choose(Saves, _settings, kind, !CloudSaves.IsOn(Saves, kind));
                }
            }

            items.Add(new MenuItem { Label = label, Value = () => CloudSaves.IsOn(Saves, kind) ? "ON" : "OFF", Activate = Change, Adjust = _ => Change() });
        }

        items.Add(Item("BACK", Back));
        return items;
    }

    // --- Mods ----------------------------------------------------------------

    private List<string> MissingMods()
    {
        var here = FolderPack.List(_main.PackDirectory);
        return CloudSaves.Mods(Saves).Where(m => !here.Contains(m)).ToList();
    }

    private List<MenuItem> ModItems()
    {
        CloudSaves.KeepMods(Saves, FolderPack.List(_main.PackDirectory));
        Say("");
        var items = new List<MenuItem> { Item("SYNC MODS TO DRIVE", SyncMods) };

        if (MissingMods().Count > 0)
        {
            items.Add(Item("FORGET MISSING MODS", () =>
            {
                MissingMods().ForEach(m => CloudSaves.ForgetMod(Saves, m));
                GoTo(Page.Mods);
            }));
        }

        items.Add(Item("BACK", Back));
        return items;
    }

    private void SyncMods()
    {
        if (!Transfer.Linked)
        {
            Say("TO SAVE YOUR MODS, LINK\nYOUR GOOGLE DRIVE UNDER\nOTHER DEVICES.");
            return;
        }

        var call = Transfer.SyncMods();
        Wait(call, () =>
        {
            GoTo(Page.Mods);
            var (error, got) = call.Result;
            Say(error == "" ? $"{got} CAME FROM YOUR DRIVE.\nIT NOW HAS ALL {FolderPack.List(_main.PackDirectory).Count} OF\nYOUR MODS." : ErrorText(error), error != "");
        });
    }

    private string ModNote()
    {
        var missing = MissingMods();
        return missing.Count == 0
            ? "YOUR ACCOUNT REMEMBERS\nWHICH MODS YOU HAVE. THE\nMODS THEMSELVES CAN GO IN\nYOUR GOOGLE DRIVE."
            : "NOT ON THIS DEVICE:\n" + string.Join('\n', missing.Take(3).Select(m => Shorten(m.ToUpperInvariant(), 26))) + (missing.Count > 3 ? $"\nAND {missing.Count - 3} MORE" : "");
    }

    // --- Other devices -------------------------------------------------------

    private List<MenuItem> DeviceItems()
    {
        var items = new List<MenuItem>
        {
            Transfer.Linked ? Item("UNLINK GOOGLE DRIVE", () => GoTo(Page.Unlink)) : Item("LINK GOOGLE DRIVE", Link),
            Item("BACK", Back),
        };

        if (!WebPage.Is)
        {
            items.Insert(1, Item("SEND OVER WI-FI/LAN", Send));
        }

        return items;
    }

    private List<MenuItem> DeviceStepItems()
    {
        var items = new List<MenuItem> { Item(_page == Page.Unlink ? "BACK" : "CANCEL", Back) };

        if (_page == Page.Unlink)
        {
            items.Insert(0, Item("UNLINK GOOGLE DRIVE", () =>
            {
                var call = Transfer.Unlink();
                Wait(call, () =>
                {
                    GoTo(Page.Devices);
                    Say(call.Result == "" ? "GOOGLE DRIVE IS UNLINKED." : ErrorText(call.Result), call.Result != "");
                });
            }));
        }

        return items;
    }

    private async void Link()
    {
        Say("");
        GoTo(Page.Linking);
        string error;

        try
        {
            error = await Transfer.Link();

            if (error == "")
            {
                error = await Transfer.SaveCopy();
            }
        }
        catch (Exception e)
        {
            GD.PushWarning("Drive: " + e.GetType().Name);
            error = "server_error";
        }

        if (IsOpen && _page == Page.Linking && error != "cancelled")
        {
            GoTo(Page.Devices);
            Say(ErrorText(error), error != "");
        }
    }

    private async void Send()
    {
        Say("");
        GoTo(Page.Send);
        var error = await Transfer.Refresh();

        if (!IsOpen || _page != Page.Send)
        {
            return;
        }

        // The key of the last time still works without the internet.
        if (Transfer.PairKey.Length == 0 || error == "signed_out" || !_main.Nearby.Give(Transfer.Copy, ImportTransfer.AllKeys()))
        {
            GoTo(Page.Devices);
            Say(ErrorText(error == "" ? "network" : error), true);
            return;
        }

        _sending = true;
    }

    /// <summary>The network and the browser are only waited for while their page is open.</summary>
    private void CheckDevicePages()
    {
        if (_sending && _main.Nearby.Delivered && _page == Page.Send)
        {
            GoTo(Page.Devices);
            Say("YOUR COPY OF THE GAME IS\nON THE OTHER DEVICE NOW.");
        }

        if (_sending && (!IsOpen || _page != Page.Send))
        {
            _sending = false;
            _main.Nearby.Stop();
        }

        if (!IsOpen || _page != Page.Linking)
        {
            Transfer.StopLinking();
        }
    }

    private void DrawDevices()
    {
        var (title, note) = _page switch
        {
            Page.Saves => ("WHAT TO SAVE", _selected >= 0 && _selected < _items.Count && _items[_selected].Label == "SETTINGS"
                ? "YOUR DEVICES SHARE THEIR\nSETTINGS. SCREEN OPTIONS\nAND RESOURCE PACKS STAY\nDIFFERENT."
                : "YOUR ACCOUNT ONLY KEEPS\nWHAT IS ON. THE REST\nSTAYS ON EACH DEVICE."),
            Page.Mods => ("MODS", ModNote()),
            Page.Linking => ("LINK GOOGLE DRIVE", "CONTINUE IN YOUR BROWSER,\nTHEN COME BACK HERE."),
            Page.Unlink => ("UNLINK GOOGLE DRIVE", "THE GAMES WILL NO LONGER\nHAVE ACCESS TO YOUR DRIVE.\nTHE COPY THAT IS ALREADY\nTHERE STAYS YOURS, AND YOU\nCAN DELETE IT IN GOOGLE\nDRIVE."),
            Page.Send => ("SEND OVER WI-FI/LAN", "WAITING FOR YOUR OTHER\nDEVICE. OPEN THE GAME\nTHERE, CHOOSE OTHER\nDEVICES, LOG IN TO THE\nSAME ACCOUNT, THEN CHOOSE\nWI-FI/LAN."),
            _ => ("OTHER DEVICES", Transfer.InDrive && Transfer.Linked
                ? "YOUR COPY OF THE GAME IS\nIN YOUR GOOGLE DRIVE.\nLOGGING IN ON A NEW\nDEVICE IS ENOUGH."
                : Transfer.Linked ? "GOOGLE DRIVE IS LINKED.\nYOUR COPY OF THE GAME\nWILL BE SAVED THERE."
                : "LINK YOUR GOOGLE DRIVE\nONCE. YOUR COPY OF THE\nGAME IS KEPT THERE, AND\nLOGGING IN ON A NEW\nDEVICE IS ENOUGH."),
        };

        DrawCentered(title, 30, SelectedColor);
        var step = _page is Page.Linking or Page.Unlink or Page.Send;
        var said = _deviceNote != "" && !step;
        DrawLines(_waiting ? "PLEASE WAIT..." : said ? _deviceNote : note, step ? 60 : _page == Page.Saves ? 160 : 140,
            !_waiting && said && _deviceError ? new Color("ff8170") : _waiting ? DimColor : TextColor);
    }
}
