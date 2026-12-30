namespace ServiceLib.ViewModels;

/// <summary>
/// SaeidP Sp6: the password prompt for a password-protected SaeidPG Android backup
/// (SNGENC01 AES-256-GCM envelope written by SaeidPG's BackupCrypto.kt).
/// </summary>
public partial class SaeidPgPasswordViewModel : MyReactiveObject, ICloseable
{
    public event EventHandler? RequestClose;

    public string WindowTitle { get; } = "SaeidPG backup password";

    public string PromptText { get; } = string.Empty;

    /// <summary>The password typed in the PasswordBox (set by the window on Confirm).</summary>
    public string Password { get; set; } = string.Empty;

    [Reactive]
    public partial string ErrorText { get; set; }

    /// <summary>True when the dialog closed with a password to try; false when cancelled.</summary>
    public bool Confirmed { get; private set; }

    /// <param name="fileName">The backup file name shown in the prompt.</param>
    /// <param name="previousError">A "wrong password" message when this prompt reopens after a failed try.</param>
    public SaeidPgPasswordViewModel(string fileName, string? previousError = null)
    {
        _config = ConfigTextHandler.Config;
        PromptText = $"“{fileName}” is a password-protected SaeidPG backup (SNGENC01 · AES-256-GCM). " +
                     "Type the backup password set in SaeidPG (Backup & Restore → Backup password). Nothing is written until the password is right.";
        ErrorText = previousError ?? string.Empty;
    }

    /// <summary>Validates and closes the dialog; the caller tries the password and re-opens on a wrong one.</summary>
    public void Confirm()
    {
        if (string.IsNullOrEmpty(Password))
        {
            ErrorText = "Type the backup password first.";
            return;
        }
        Confirmed = true;
        ErrorText = string.Empty;
        RequestClose?.Invoke(this, EventArgs.Empty);
    }

    public void Cancel()
    {
        Confirmed = false;
        RequestClose?.Invoke(this, EventArgs.Empty);
    }
}
