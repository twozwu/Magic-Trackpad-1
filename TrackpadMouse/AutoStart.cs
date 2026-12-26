using Microsoft.Win32;

namespace TrackpadMouse;

/// <summary>Starts the program when this user signs in. Needs no administrator rights.</summary>
public sealed class AutoStart(string program, string keyPath = @"Software\Microsoft\Windows\CurrentVersion\Run")
{
    private const string Name = "TrackpadMouse";
    private readonly string _command = $"\"{program}\"";

    /// <summary>False when the entry names another copy, so a moved program shows as not enabled.</summary>
    public bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath);
            return string.Equals(key?.GetValue(Name) as string, _command, StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(keyPath);
            if (value) key.SetValue(Name, _command);
            else key.DeleteValue(Name, false);
        }
    }
}
