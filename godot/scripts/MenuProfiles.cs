using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>The title menu's list of profiles: choosing, adding, renaming and deleting them.</summary>
public partial class MenuOverlay
{
    private string _profileNote = "";

    /// <summary>What the note is about, as long as a profile is selected.</summary>
    private int ProfileAt(int row) => row >= 0 && row < Listed.Length ? Listed[row] : 0;

    private int[] Listed => Profiles.All.Where(id => _page == Page.Profiles || Profiles.CanDelete(id)).ToArray();

    private List<MenuItem> ProfileItems()
    {
        _profileNote = "";
        _accountOf = 0;
        var items = Listed.Select(id => _page == Page.Profiles
            ? Item(Profiles.NameOf(id), () => ChooseProfile(id))
            : Careful(Profiles.NameOf(id), () => DeleteProfile(id))).ToList();

        if (_page == Page.Profiles)
        {
            if (Profiles.All.Count < Profiles.Limit)
            {
                items.Add(Item("NEW PROFILE", () => Type("NEW PROFILE", "", Profiles.NameLength, AddProfile)));
            }

            items.Add(Item("CHANGE NAME", () => Type("CHANGE NAME", Profiles.GivenName(Profiles.Active), Profiles.NameLength, name => Profiles.Rename(Profiles.Active, name))));

            if (Profiles.All.Count > 1)
            {
                items.Add(Item("DELETE PROFILE", () => GoTo(Page.DeleteProfile)));
            }
        }

        items.Add(Item("BACK", Back));
        return items;
    }

    private void ChooseProfile(int id)
    {
        if (id == Profiles.Active)
        {
            GoTo(Page.Title);
        }
        else if (!_main.CanChangeProfile)
        {
            _profileNote = "WAIT UNTIL THE DOWNLOAD OR SYNC IS DONE, AND LEAVE THE ONLINE ROOM FIRST.";
        }
        else if (!_main.ChooseProfile(id))
        {
            _profileNote = "THAT DIDN'T WORK. IS THERE ENOUGH SPACE?";
        }
    }

    private void AddProfile(string name)
    {
        // Not while the page for typing is still being left
        Callable.From(() =>
        {
            var id = _main.CanChangeProfile ? Profiles.Add(name.Trim()) : 0;

            if (id != 0)
            {
                ChooseProfile(id);
            }
            else
            {
                _profileNote = _main.CanChangeProfile ? "THAT DIDN'T WORK. IS THERE ENOUGH SPACE?" : "WAIT UNTIL THE DOWNLOAD OR SYNC IS DONE, AND LEAVE THE ONLINE ROOM FIRST.";
            }
        }).CallDeferred();
    }

    private void DeleteProfile(int id)
    {
        var worked = Profiles.Delete(id);
        GoTo(Page.DeleteProfile);
        _profileNote = worked ? "" : "THAT DIDN'T WORK. IS THERE ENOUGH SPACE?";
    }

    private void DrawProfiles()
    {
        DrawPanel(Panel);
        DrawCentered(_page == Page.Profiles ? "PROFILES" : "DELETE PROFILE", 30, SelectedColor);
        DrawList();
        var id = ProfileAt(_selected);
        var note = _profileNote != "" ? _profileNote
            : _sure >= 0 ? "PRESS AGAIN TO DELETE IT WITH ALL ITS SAVES, SETTINGS AND MODS."
            : _page == Page.DeleteProfile && Listed.Length == 0 ? "THE FIRST PROFILE AND THE ONE IN USE CAN'T BE DELETED."
            : id == 0 && _page == Page.Profiles && _items[Math.Clamp(_selected, 0, _items.Count - 1)].Label == "NEW PROFILE" ? "IT STARTS WITH THE SETTINGS OF THIS PROFILE, AND WITHOUT SAVES OR MODS. THE NAME CAN STAY EMPTY."
            : id == 0 ? "EACH PROFILE HAS ITS OWN SAVES, SETTINGS, MODS AND ACCOUNT."
            : (id == Profiles.Active ? "THIS PROFILE IS IN USE.\n" : "") + (AccountShown(id) is { Length: > 0 } account ? "ACCOUNT: " + account : "NO ACCOUNT YET");
        DrawNote(note, HasBigButtons ? 60 : 174, _profileNote != "" || _sure >= 0 ? WarningColor : DimColor);
    }

    private int _accountOf;
    private string _accountName = "";

    /// <summary>Its file is only read when another profile is selected.</summary>
    private string AccountShown(int id)
    {
        if (_accountOf != id)
        {
            (_accountOf, _accountName) = (id, Profiles.AccountOf(id));
        }

        return _accountName;
    }
}
