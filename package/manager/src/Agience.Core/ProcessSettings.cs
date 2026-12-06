using System.Text.Json;

namespace Agience.Core;

/// <summary>
/// Where the Processes page reads from: the MCP endpoint, the collection, and the API key it signs
/// in with.
/// </summary>
/// <remarks>
/// The key is stored only as the bytes <c>protect</c> returns (DPAPI for the current user, in the
/// application), base64 in the file, so the file alone signs nobody in.
/// </remarks>
public sealed class ProcessSettings
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>The settings file beside the configuration.</summary>
    public static string File => Path.Combine(Paths.Root, "processes.json");

    public string Endpoint { get; set; } = "";

    public string Collection { get; set; } = "";

    public string ProtectedKey { get; set; } = "";

    /// <summary>True when there is enough to sign in and read.</summary>
    public bool Complete => Endpoint.Length > 0 && Collection.Length > 0 && ProtectedKey.Length > 0;

    /// <summary>The key, unprotected; empty when there is none or it cannot be read on this account.</summary>
    public string Key(Func<byte[], byte[]> unprotect)
    {
        if (ProtectedKey.Length == 0)
        {
            return "";
        }

        try
        {
            return System.Text.Encoding.UTF8.GetString(unprotect(Convert.FromBase64String(ProtectedKey)));
        }
        catch (Exception ex) when (ex is FormatException or System.Security.Cryptography.CryptographicException)
        {
            return "";
        }
    }

    /// <summary>Keep a key, protected.</summary>
    public void SetKey(string key, Func<byte[], byte[]> protect) =>
        ProtectedKey = key.Length == 0
            ? ""
            : Convert.ToBase64String(protect(System.Text.Encoding.UTF8.GetBytes(key)));

    /// <summary>The settings in a file; empty settings when it is missing or unreadable.</summary>
    public static ProcessSettings Load(string? path = null)
    {
        try
        {
            return JsonSerializer.Deserialize<ProcessSettings>(System.IO.File.ReadAllText(path ?? File), Options)
                ?? new ProcessSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new ProcessSettings();
        }
    }

    /// <summary>Write the settings, through a temporary file so a crash never leaves half of one.</summary>
    public void Save(string? path = null)
    {
        var target = path ?? File;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temp = target + ".tmp";
        System.IO.File.WriteAllText(temp, JsonSerializer.Serialize(this, Options));
        System.IO.File.Move(temp, target, overwrite: true);
    }
}
