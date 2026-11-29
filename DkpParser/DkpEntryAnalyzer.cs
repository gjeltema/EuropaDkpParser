// -----------------------------------------------------------------------
// DkpEntryAnalyzer.cs Copyright 2025 Craig Gjeltema
// -----------------------------------------------------------------------

namespace DkpParser;

using System.Text.RegularExpressions;
using Gjeltema.Logging;

internal sealed partial class DkpEntryAnalyzer : IDkpEntryAnalyzer
{
    private const string LogPrefix = $"[{nameof(DkpEntryAnalyzer)}]";
    private readonly Regex _findDigits = FindDigitsRegex();
    private DkpSpentAnalyzer _dkpSpentAnalyzer;
    private RaidEntries _raidEntries;

    public void AnalyzeLootCalls(LogParseResults logParseResults, RaidEntries raidEntries)
    {
        _raidEntries = raidEntries;
        _dkpSpentAnalyzer = new DkpSpentAnalyzer();

        foreach (EqLogFile log in logParseResults.EqLogFiles)
        {
            IEnumerable<EqLogEntry> dkpLogEntries = log.LogEntries
                .Where(x => x.EntryType == LogEntryType.DkpSpent);

            ICollection<DkpEntry> dkpEntries = ExtractDkpSpentInfo(dkpLogEntries);
            foreach (DkpEntry dkpEntry in dkpEntries)
            {
                _raidEntries.DkpEntries.Add(dkpEntry);
            }

            IEnumerable<DkpEntry> possibleDkpEntries = log.LogEntries
                .Where(x => x.EntryType == LogEntryType.PossibleDkpSpent)
                .Select(ProcessPossibleDkpspentCalls)
                .Where(x => x != null);

            foreach (DkpEntry possibleDkpEntry in possibleDkpEntries)
            {
                _raidEntries.DkpEntries.Add(possibleDkpEntry);
            }
        }
    }

    [GeneratedRegex("\\d+", RegexOptions.Compiled)]
    private static partial Regex FindDigitsRegex();

    private void CheckDkpPlayerName(DkpEntry dkpEntry)
    {
        if (dkpEntry.PossibleError != PossibleError.None)
            return;

        foreach (PlayerLooted playerLootedEntry in _raidEntries.PlayerLootedEntries.Where(x => x.PlayerName.Equals(dkpEntry.CharacterName, StringComparison.OrdinalIgnoreCase)))
        {
            if (playerLootedEntry.ItemLooted == dkpEntry.Item)
                return;
        }

        bool characterNameFound = CharacterInfoProvider.Instance.CharacterExistsOnDkpServer(dkpEntry.CharacterName)
            || _raidEntries.AllCharactersInRaid.Any(x => x.CharacterName.Equals(dkpEntry.CharacterName, StringComparison.OrdinalIgnoreCase));

        if (!characterNameFound)
        {
            dkpEntry.PossibleError = PossibleError.DkpSpentPlayerNameTypo;
            return;
        }
    }

    private ICollection<DkpEntry> ExtractDkpSpentInfo(IEnumerable<EqLogEntry> dkpLogEntries)
    {
        List<DkpEntry> dkpEntries = [];
        foreach (EqLogEntry dkpLogEntry in dkpLogEntries)
        {
            dkpLogEntry.Visited = true;

            Log.Debug($"{LogPrefix} Processing {dkpLogEntry.FullLogLine}");

            try
            {
                // Trim the end single-quote
                string logLine = dkpLogEntry.LogLine[..^1];
                string messageSender = GetMessageSenderName(logLine);
                if (string.IsNullOrEmpty(messageSender))
                {
                    Log.Warning($"{LogPrefix} Unable to extract message sender from: {dkpLogEntry.FullLogLine}");
                    continue;
                }

                IEnumerable<DkpEntry> extractedEntries = _dkpSpentAnalyzer.ExtractDkpSpentInfo(logLine, dkpLogEntry.Channel, dkpLogEntry.Timestamp, messageSender);
                foreach (DkpEntry dkpEntry in extractedEntries)
                {
                    dkpEntry.RawLogLine = dkpLogEntry.FullLogLine;

                    if (dkpEntry.CharacterName == Constants.Rot)
                    {
                        Log.Debug($"{LogPrefix} DKP call ({dkpLogEntry.FullLogLine}) is for {Constants.Rot}.");
                        continue;
                    }

                    if (logLine.IndexOf(Constants.Undo) > 0 || logLine.IndexOf(Constants.Remove) > 0)
                    {
                        Log.Debug($"{LogPrefix} DKP call ({dkpLogEntry.FullLogLine}) is an {Constants.Undo} or {Constants.Remove}.");

                        DkpEntry toBeRemoved = GetAssociatedDkpEntry(_raidEntries, dkpEntry);
                        if (toBeRemoved != null)
                        {
                            _raidEntries.DkpEntries.Remove(toBeRemoved);
                        }
                        continue;
                    }

                    CheckDkpPlayerName(dkpEntry);

                    dkpEntries.Add(dkpEntry);
                }
            }
            catch (Exception ex)
            {
                EuropaDkpParserException eex = new("An unexpected error occurred when analyzing a DKPSPENT call.", dkpLogEntry.FullLogLine, ex);
                throw eex;
            }
        }

        return dkpEntries;
    }

    private DkpEntry GetAssociatedDkpEntry(RaidEntries raidEntries, DkpEntry dkpEntry)
    {
        DkpEntry associatedEntry = raidEntries.DkpEntries
            .Where(x => x.Timestamp < dkpEntry.Timestamp && x.CharacterName == dkpEntry.CharacterName && x.Item == dkpEntry.Item)
            .MaxBy(x => x.Timestamp);

        return associatedEntry;
    }

    private string GetDigits(string endText)
    {
        Match m = _findDigits.Match(endText);
        return m.Value;
    }

    private string GetMessageSenderName(string logLine)
    {
        int indexOfSpace = logLine.IndexOf(' ');
        if (indexOfSpace < 3)
        {
            Log.Warning($"{LogPrefix} First index of space is too low: {logLine}");
            return string.Empty;
        }

        string auctioneerName = logLine[0..indexOfSpace].Trim();
        return auctioneerName;
    }

    private DkpEntry ProcessPossibleDkpspentCalls(EqLogEntry entry)
    {
        entry.Visited = true;

        string logLine = entry.LogLine;
        if (logLine.Length < 25)
        {
            Log.Info($"{LogPrefix} {nameof(ProcessPossibleDkpspentCalls)} Log line is too short: {entry.FullLogLine}");
            return null;
        }

        string dkpValueText = GetDigits(logLine);
        if (!int.TryParse(dkpValueText, out int dkpValue))
        {
            Log.Info($"{LogPrefix} {nameof(ProcessPossibleDkpspentCalls)} Unable to parse DKP value from '{dkpValueText}', extracted from {entry.FullLogLine}");
            return null;
        }

        if (entry.Channel != EqChannel.Raid && entry.Channel != EqChannel.Guild)
        {
            Log.Info($"{LogPrefix} {nameof(ProcessPossibleDkpspentCalls)} Possible entry not in valid channel: {entry.FullLogLine}");
            return null;
        }

        DkpEntry dkpEntry = new()
        {
            Timestamp = entry.Timestamp,
            RawLogLine = entry.FullLogLine,
            Channel = entry.Channel,
            DkpSpent = dkpValue,
            PossibleError = PossibleError.MalformedDkpSpentLine
        };

        return dkpEntry;
    }
}

public interface IDkpEntryAnalyzer
{
    void AnalyzeLootCalls(LogParseResults logParseResults, RaidEntries raidEntries);
}
