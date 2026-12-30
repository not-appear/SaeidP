namespace ServiceLib.Services.SaeidPgImport;

/// <summary>One entry of the preview dialog's scope selector: All groups, one subscription, or Ungrouped.</summary>
public sealed record SaeidPgImportGroupOption(string ScopeKey, string Label, int ProfileCount, bool IsUngrouped);

/// <summary>
/// What the preview dialog shows before anything is written: counts found in the backup, what
/// will be skipped and why, and the scope choices. Pure (no I/O) so it is unit-tested together
/// with the mapper.
/// </summary>
public sealed class SaeidPgImportPreview
{
    public string FileName { get; private init; } = string.Empty;

    public bool WasEncrypted { get; private init; }

    public IReadOnlyList<SaeidPgImportGroupOption> GroupOptions { get; private init; } = [];

    public int GroupCount { get; private init; }

    public int SubscriptionCount { get; private init; }

    public int ProfilesTotal { get; private init; }

    public int ImportableProfiles { get; private init; }

    public int StandardProfiles { get; private init; }

    public int AetherProfiles { get; private init; }

    public int CustomProfiles { get; private init; }

    public int SkippedProfiles { get; private init; }

    public IReadOnlyDictionary<string, int> SkippedReasons { get; private init; } = new Dictionary<string, int>();

    public bool HasDirectExceptions { get; private init; }

    public int OwnListEntries { get; private init; }

    public int OwnListInvalid { get; private init; }

    public bool DirectExceptionsEnabled { get; private init; }

    public bool HasRoutingRules { get; private init; }

    public int RoutingRules { get; private init; }

    public int RoutingRulesSkipped { get; private init; }

    public int RoutingRulesSkippedProcessOnly { get; private init; }

    public bool HasIranPresetMode { get; private init; }

    public string? IranPresetMode { get; private init; }

    public IReadOnlyList<string> Warnings { get; private init; } = [];

    /// <summary>The text block shown at the top of the preview dialog (reads top to bottom).</summary>
    public string SummaryText { get; private init; } = string.Empty;

    public static SaeidPgImportPreview Build(SaeidPgBackup backup)
    {
        var options = new List<SaeidPgImportGroupOption>
        {
            new(SaeidPgImportOptions.AllScope,
                $"All groups — {backup.Groups.Count} group(s), {backup.AllProfiles.Count()} profile(s)",
                backup.AllProfiles.Count(), false),
        };
        foreach (var group in backup.Groups)
        {
            var label = group.IsUngrouped
                ? $"Ungrouped — {group.Profiles.Count} profile(s)"
                : $"{group.Name} — {group.Profiles.Count} profile(s)";
            options.Add(new SaeidPgImportGroupOption(group.ScopeKey, label, group.Profiles.Count, group.IsUngrouped));
        }

        var standard = 0;
        var aether = 0;
        var custom = 0;
        var skipped = 0;
        var reasons = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var entry in backup.AllProfiles)
        {
            var mapped = SaeidPgImportMapper.MapProfile(entry, string.Empty);
            if (mapped.IsSkipped || mapped.Profile == null)
            {
                skipped++;
                var reason = mapped.SkipReason ?? "skipped";
                reasons[reason] = reasons.GetValueOrDefault(reason) + 1;
                continue;
            }
            switch (mapped.Profile.ConfigType)
            {
                case EConfigType.Aether:
                    aether++;
                    break;
                case EConfigType.Custom:
                    custom++;
                    break;
                default:
                    standard++;
                    break;
            }
        }

        var direct = SaeidPgImportMapper.MapDirectExceptions(backup.DirectExceptionLines);
        var rules = SaeidPgImportMapper.MapRules(backup.RoutingRules);

        var lines = new List<string>
        {
            $"File: {backup.FileName}{(backup.WasEncrypted ? "  ·  password-protected (SNGENC01, decrypted)" : "  ·  not encrypted")}",
            $"Groups: {backup.Groups.Count} ({backup.Groups.Count(t => !t.IsUngrouped)} subscription(s)" +
            (backup.Groups.Any(t => t.IsUngrouped) ? " + Ungrouped" : string.Empty) + $")  ·  profiles: {backup.ProfilesTotal()}",
            $"  • Importable: {standard + aether + custom}  ({standard} standard, {aether} Aether, {custom} Custom raw config(s))",
        };
        if (skipped > 0)
        {
            lines.Add($"  • Skipped: {skipped}  (" +
                      string.Join(", ", reasons.OrderByDescending(t => t.Value).Select(t => $"{t.Value}× {t.Key}")) + ")");
        }
        if (backup.HasDirectExceptions)
        {
            lines.Add($"Own List: {direct.Entries.Count} entr{(direct.Entries.Count == 1 ? "y" : "ies")}" +
                      (backup.DirectExceptionsEnabled ? " (enabled)" : " (disabled on the phone)") +
                      (direct.Invalid.Count > 0 ? $"  ·  {direct.Invalid.Count} unsupported entr{(direct.Invalid.Count == 1 ? "y" : "ies")} will be skipped" : string.Empty));
        }
        else
        {
            lines.Add("Own List: not in this backup");
        }
        if (backup.HasRoutingRules)
        {
            var ruleSkips = rules.SkippedProcessRules + rules.SkippedUnknownOutbound + rules.SkippedEmpty;
            lines.Add($"Routing rules: {rules.Rules.Count} rule(s) will go into the SaeidPG routing set" +
                      (ruleSkips > 0 ? $"  ·  {ruleSkips} skipped" +
                                       (rules.SkippedProcessRules > 0 ? $" ({rules.SkippedProcessRules} Android package-name rule(s))" : string.Empty) : string.Empty));
        }
        else
        {
            lines.Add("Routing rules: not in this backup");
        }
        lines.Add(backup.HasIranPresetMode
            ? $"Iran preset mode on the phone: {backup.IranPresetMode}  (" + backup.IranPresetMode switch
            {
                SaeidPgBackup.IranModeIran => "turns SaeidP's Iran preset ON)",
                SaeidPgBackup.IranModeGlobal => "turns the preset OFF → Global routing)",
                _ => "own rules → activates the SaeidPG routing set)",
            } + ")"
            : "Iran preset mode: not in this backup");
        if (backup.Warnings.Count > 0)
        {
            lines.Add($"Notes: {string.Join(" · ", backup.Warnings.Take(4))}" +
                      (backup.Warnings.Count > 4 ? $" (+{backup.Warnings.Count - 4} more)" : string.Empty));
        }

        return new SaeidPgImportPreview
        {
            FileName = backup.FileName,
            WasEncrypted = backup.WasEncrypted,
            GroupOptions = options,
            GroupCount = backup.Groups.Count,
            SubscriptionCount = backup.Groups.Count(t => !t.IsUngrouped),
            ProfilesTotal = backup.ProfilesTotal(),
            ImportableProfiles = standard + aether + custom,
            StandardProfiles = standard,
            AetherProfiles = aether,
            CustomProfiles = custom,
            SkippedProfiles = skipped,
            SkippedReasons = reasons,
            HasDirectExceptions = backup.HasDirectExceptions,
            OwnListEntries = direct.Entries.Count,
            OwnListInvalid = direct.Invalid.Count,
            DirectExceptionsEnabled = backup.DirectExceptionsEnabled,
            HasRoutingRules = backup.HasRoutingRules,
            RoutingRules = rules.Rules.Count,
            RoutingRulesSkipped = rules.SkippedProcessRules + rules.SkippedUnknownOutbound + rules.SkippedEmpty,
            RoutingRulesSkippedProcessOnly = rules.SkippedProcessRules,
            HasIranPresetMode = backup.HasIranPresetMode,
            IranPresetMode = backup.IranPresetMode,
            Warnings = backup.Warnings,
            SummaryText = string.Join(Environment.NewLine, lines),
        };
    }
}

internal static class SaeidPgBackupExtensions
{
    public static int ProfilesTotal(this SaeidPgBackup backup) => backup.AllProfiles.Count();
}
