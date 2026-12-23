using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Smb2Godot;

/// <summary>The menu's pages for Butt Wipe Accounts.</summary>
public partial class MenuOverlay
{
    private enum Form { LogIn, SignUp, Recover, Delete }

    private const int PasswordLength = 64, PasswordLeast = 8, CodeLength = 40;

    private readonly Dictionary<string, string> _form = new();
    private Form _formKind;
    private string _formError = "";
    private bool _waiting;

    private Accounts Account => _main.Accounts;

    private void OpenAccount()
    {
        GoTo(Page.Account);

        if (Account.SignedIn)
        {
            _ = Account.Sync();
            _ = Transfer.KeepUp();
        }
    }

    /// <summary>The account or its save changed, maybe while its page is open.</summary>
    public void RefreshAccount()
    {
        // Signed out on another page of the account
        if (IsOpen && !_waiting && !Account.SignedIn && _page is Page.Saves or Page.Mods or Page.Devices or Page.Unlink or Page.Send or Page.Linking)
        {
            GoTo(Page.Account);
            return;
        }

        if (IsOpen && _page is Page.Account or Page.Devices && !_waiting)
        {
            var selected = _selected;
            GoTo(_page);
            _selected = Math.Min(selected, _items.Count - 1);
        }
    }

    private MenuItem FileRow()
    {
        void Next(int direction)
        {
            if (!Account.Busy)
            {
                _main.SelectSlot(Wrap(Saves.Slot - 1 + direction, Progress.Slots) + 1);
            }
        }

        return new MenuItem { Label = $"< FILE {Saves.Slot} - {Progress.Describe(Saves.Slot)} >", Adjust = Next, Activate = () => Next(1) };
    }

    private List<MenuItem> AccountItems()
    {
        if (!Account.SignedIn)
        {
            return new List<MenuItem>
            {
                FileRow(),
                Item("LOG IN", () => OpenForm(Form.LogIn)),
                Item("CREATE ACCOUNT", () => OpenForm(Form.SignUp)),
                Item("FORGOT PASSWORD", () => OpenForm(Form.Recover)),
                Item("BACK", Back),
            };
        }

        if (Account.Conflict)
        {
            return new List<MenuItem>
            {
                Item("KEEP THIS DEVICE'S", () => _ = Account.Resolve(true)),
                Item("KEEP THE ACCOUNT'S", () => _ = Account.Resolve(false)),
                Item("DECIDE LATER", Back),
            };
        }

        return new List<MenuItem>
        {
            FileRow(),
            Item("SYNC NOW", () => _ = Account.Sync()),
            Item("OTHER DEVICES", OpenDevices),
            Item("WHAT TO SAVE", () => GoTo(Page.Saves)),
            Item("MODS", () => GoTo(Page.Mods)),
            Item("LOG OUT", () => Wait(Account.LogOut(), () => GoTo(Page.Account))),
            Item("DELETE ACCOUNT", () => OpenForm(Form.Delete)),
            Item("BACK", Back),
        };
    }

    private void OpenForm(Form kind)
    {
        var name = _form.GetValueOrDefault("NAME", "");
        _form.Clear();
        _form["NAME"] = name;
        _formKind = kind;
        _formError = "";
        GoTo(Page.AccountForm);
    }

    private static string FormTitle(Form kind) => kind switch
    {
        Form.LogIn => "LOG IN", Form.SignUp => "CREATE ACCOUNT", Form.Recover => "FORGOT PASSWORD", _ => "DELETE ACCOUNT",
    };

    private MenuItem Field(string label, int length)
    {
        var hidden = label is "PASSWORD" or "REPEAT" or "NEW PASSWORD";
        string Text() => _form.GetValueOrDefault(label, "");

        return new MenuItem
        {
            Label = label,
            Field = true,
            Value = () => hidden ? new string('*', Math.Min(Text().Length, 10)) : Shorten(Text(), 16),
            Activate = () =>
            {
                Type(label, Text(), length, text => { _form[label] = text; _formError = ""; });
                _typingExact = true;
                _typingHidden = hidden;
                _typed = Text();
            },
        };
    }

    private List<MenuItem> FormItems()
    {
        var items = new List<MenuItem>();

        if (_formKind != Form.Delete)
        {
            items.Add(Field("NAME", 16));
        }

        if (_formKind == Form.Recover)
        {
            items.Add(Field("RECOVERY CODE", CodeLength));
        }

        items.Add(Field(_formKind == Form.Recover ? "NEW PASSWORD" : "PASSWORD", PasswordLength));

        if (_formKind == Form.SignUp)
        {
            items.Add(Field("REPEAT", PasswordLength));
        }

        items.Add(_formKind == Form.Delete ? Careful("DELETE", Submit) : Item(_formKind switch { Form.LogIn => "LOG IN", Form.SignUp => "CREATE ACCOUNT", _ => "SET NEW PASSWORD" }, Submit));
        items.Add(Item("BACK", Back));
        return items;
    }

    private string FormProblem(string name, string password)
    {
        if (_formKind != Form.Delete && (name.Length is < 3 or > 16 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
        {
            return "bad_username";
        }

        if (password == "")
        {
            return "no_password";
        }

        if (_formKind is Form.SignUp or Form.Recover && password.Length < PasswordLeast)
        {
            return "short_password";
        }

        if (_formKind == Form.SignUp && password != _form.GetValueOrDefault("REPEAT", ""))
        {
            return "repeat";
        }

        return _formKind == Form.Recover && _form.GetValueOrDefault("RECOVERY CODE", "") == "" ? "wrong_recovery" : "";
    }

    private void Submit()
    {
        var name = _form.GetValueOrDefault("NAME", "");
        var password = _form.GetValueOrDefault(_formKind == Form.Recover ? "NEW PASSWORD" : "PASSWORD", "");
        _formError = FormProblem(name, password);

        if (_formError != "")
        {
            return;
        }

        var call = _formKind switch
        {
            Form.LogIn => Account.LogIn(name, password),
            Form.SignUp => Account.SignUp(name, password),
            Form.Recover => Account.Recover(name, _form["RECOVERY CODE"].Trim(), password),
            _ => Account.Delete(password),
        };

        Wait(call, () =>
        {
            _formError = call.Result;

            if (_formError != "")
            {
                return;
            }

            _form.Clear();
            GoTo(Account.RecoveryCode != "" ? Page.AccountCode : Page.Account);

            if (Account.SignedIn)
            {
                _ = Account.Sync();
                _ = Transfer.KeepUp();
            }
        });
    }

    /// <summary>Nothing can be pressed until the server has answered.</summary>
    private async void Wait(Task call, Action then)
    {
        _waiting = true;

        try
        {
            await call;
        }
        catch (Exception e)
        {
            GD.PushWarning("Account: " + e.GetType().Name);
            _waiting = false;
            _formError = "server_error";
            return;
        }

        _waiting = false;

        if (IsOpen && InAccount)
        {
            then();
        }
    }

    private List<MenuItem> CodeItems() => new()
    {
        Item("COPY CODE", () => { DisplayServer.ClipboardSet(Account.RecoveryCode); ShowMessage("COPIED. PASTE IT SOMEWHERE."); }),
        Item("I HAVE SAVED IT", () => { Account.ForgetCode(); GoTo(Page.Account); }),
    };

    // At most 26 letters fit on a line.
    private static string ErrorText(string error) => error switch
    {
        "" => "",
        "offline" => "CAN'T REACH THE SERVER.\nCHECK YOUR CONNECTION.",
        "username_taken" => "THAT NAME IS TAKEN.",
        "wrong_login" => "WRONG NAME OR PASSWORD.",
        "wrong_recovery" => "WRONG NAME OR\nRECOVERY CODE.",
        "signed_out" => "YOU WERE SIGNED OUT.\nLOG IN AGAIN.",
        "too_many_attempts" => "TOO MANY TRIES. WAIT A\nWHILE, THEN TRY AGAIN.",
        "bad_username" => "NAMES HAVE 3 TO 16\nLETTERS, NUMBERS, - OR _",
        "no_password" => "ENTER YOUR PASSWORD.",
        "short_password" => "PASSWORDS NEED AT\nLEAST 8 CHARACTERS.",
        "repeat" => "THE TWO PASSWORDS\nARE DIFFERENT.",
        "too_large" => "THIS FILE IS TOO BIG\nTO STORE ONLINE.",
        "damaged_save" => "THE ONLINE SAVE COULDN'T BE\nREAD. NOTHING WAS CHANGED.",
        "network" => "THIS NETWORK CAN'T BE USED.\nCHECK YOUR WI-FI, THEN\nTRY AGAIN.",
        "damaged" => "THE COPY ARRIVED DAMAGED.\nTRY AGAIN.",
        "not_in_drive" => "THERE IS NO COPY IN YOUR\nGOOGLE DRIVE.",
        "drive_not_linked" => "GOOGLE DRIVE ISN'T LINKED\nANYMORE.",
        "drive_offline" => "CAN'T REACH GOOGLE DRIVE.\nTRY AGAIN LATER.",
        "drive_refused" => "GOOGLE DRIVE REFUSED.\nIT MAY BE FULL.",
        "drive_unavailable" => "GOOGLE DRIVE CAN'T BE\nLINKED YET.",
        "link_expired" => "THAT TOOK TOO LONG.\nTRY AGAIN.",
        "no_mods" => "THERE ARE NO MODS ON\nTHIS DEVICE.",
        "mods_too_large" => "YOUR MODS ARE TOO LARGE\nTO SAVE TOGETHER.",
        "mods_unreadable" => "THE MODS COULDN'T BE READ.",
        _ => "SOMETHING WENT WRONG ON\nTHE SERVER. TRY AGAIN LATER.",
    };

    private void DrawLines(string text, int y, Color color)
    {
        foreach (var line in Wrapped(text, 27))
        {
            DrawCentered(line, y, color);
            y += 10;
        }
    }

    private void DrawAccount()
    {
        DrawPanel(Panel);
        var warning = new Color("ff8170");

        switch (_page)
        {
            case Page.AccountForm:
                DrawCentered(FormTitle(_formKind), 30, SelectedColor);

                if (_formKind == Form.Delete)
                {
                    DrawLines("THIS DELETES YOUR ACCOUNT\nAND ITS ONLINE PROGRESS IN\nEVERY DEFINITIVE EDITION\nGAME. PROGRESS ON THIS\nDEVICE STAYS.", 44, TextColor);
                }

                DrawLines(_waiting ? "PLEASE WAIT..." : _sure >= 0 ? "PRESS AGAIN TO DELETE.\nTHIS CAN'T BE UNDONE." : ErrorText(_formError), 188, _waiting ? DimColor : warning);
                break;

            case Page.AccountCode:
                DrawCentered("RECOVERY CODE", 30, SelectedColor);
                var code = Account.RecoveryCode;

                for (var i = 0; i < code.Length; i += 24)
                {
                    DrawCentered(code.Substring(i, Math.Min(24, code.Length - i)), 50 + (i / 24 * 11), SelectedColor);
                }

                DrawLines("KEEP THIS CODE SOMEWHERE\nSAFE. IT IS THE ONLY WAY\nBACK IN IF YOU FORGET YOUR\nPASSWORD, AND IT IS SHOWN\nONLY ONCE.", 160, TextColor);
                break;

            case not Page.Account:
                DrawDevices();
                break;

            default:
                DrawCentered(Account.Conflict ? "TWO DIFFERENT SAVES" : Account.SignedIn ? Account.Username : "BUTT WIPE ACCOUNTS", 30, SelectedColor);
                var note = _waiting || Account.Busy ? "PLEASE WAIT..."
                    : Account.Conflict ? "THIS DEVICE AND YOUR\nACCOUNT BOTH HAVE NEW\nPROGRESS. WHICH ONE DO\nYOU WANT TO KEEP?"
                    : Account.LastError != "" ? ErrorText(Account.LastError)
                    : !Account.SignedIn ? "ONE ACCOUNT FOR EVERY\nDEFINITIVE EDITION GAME.\nIT KEEPS THIS FILE'S\nPROGRESS ONLINE."
                    : Account.SyncedAt is { } time ? "SYNCED " + time.ToString("yyyy-MM-dd HH:mm") : "NOT SYNCED YET";
                DrawLines(note, 172, Account.LastError != "" && !Account.Busy ? warning : DimColor);
                break;
        }

        DrawList();
    }
}
