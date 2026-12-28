using Godot;
using System;
using System.Text.Json;
using System.Threading.Tasks;

namespace Smb2Godot;

/// <summary>
/// What is different in the browser version. A page can't look into folders:
/// players hand it files, or get them as downloads. It has a single thread,
/// and no way to devices on the same network.
/// </summary>
public static class WebPage
{
    private const double KeepEvery = 2; // seconds

    public static readonly bool Is = OS.HasFeature("web");

    private static JavaScriptObject _answer;
    private static double _keepIn = KeepEvery;

    /// <summary>Lets the player choose a file. Nothing happens when they choose none.</summary>
    public static void Choose(string endings, Action<string, byte[]> chosen)
    {
        Ask("smbFileChosen", answer => chosen(answer[0].AsString(), Convert.FromBase64String(answer[1].AsString())), $$"""
            (function() {
                const input = document.createElement('input');
                input.type = 'file';
                input.accept = {{Quote(endings)}};
                input.onchange = function() {
                    const file = input.files[0];
                    if (!file || file.size > 50000000) return;
                    const reader = new FileReader();
                    reader.onload = function() { window.smbFileChosen(file.name, reader.result.split(',')[1] || ''); };
                    reader.readAsDataURL(file);
                };
                input.click();
            })();
            """);
    }

    public static void Download(byte[] file, string name) => JavaScriptBridge.DownloadBuffer(file, name);

    /// <summary>The same slow key as <see cref="Accounts"/> makes, by the browser itself, which is much faster.</summary>
    public static Task<string> MakeKey(string password, string salt, int iterations)
    {
        var made = new TaskCompletionSource<string>();
        Ask("smbKeyMade", answer => made.TrySetResult(answer[0].AsString()), $$"""
            (async function() {
                try {
                    const text = new TextEncoder();
                    const key = await crypto.subtle.importKey('raw', text.encode({{Quote(password)}}), 'PBKDF2', false, ['deriveBits']);
                    const bits = await crypto.subtle.deriveBits({name: 'PBKDF2', hash: 'SHA-256', salt: text.encode({{Quote(salt)}}), iterations: {{iterations}}}, key, 256);
                    window.smbKeyMade(Array.from(new Uint8Array(bits), b => b.toString(16).padStart(2, '0')).join(''));
                } catch (error) {
                    window.smbKeyMade('');
                }
            })();
            """);
        return made.Task;
    }

    /// <summary>Browsers only keep what is written after being told so.</summary>
    public static void KeepFiles(double delta)
    {
        if (Is && (_keepIn -= delta) <= 0)
        {
            _keepIn = KeepEvery;
            JavaScriptBridge.ForceFsSync();
        }
    }

    private static void Ask(string name, Action<Godot.Collections.Array> answered, string script)
    {
        _answer = JavaScriptBridge.CreateCallback(Callable.From(answered)); // has to stay until the answer is there
        JavaScriptBridge.GetInterface("window").Set(name, _answer);
        JavaScriptBridge.Eval(script, true);
    }

    private static string Quote(string text) => JsonSerializer.Serialize(text, SaveJson.Default.String);
}
