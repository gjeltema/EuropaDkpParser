// -----------------------------------------------------------------------
// DkpSpentAnalyzer.cs Copyright 2025 Craig Gjeltema
// -----------------------------------------------------------------------

namespace DkpParser;

using System.Text.RegularExpressions;
using Gjeltema.Logging;

internal sealed partial class DkpSpentAnalyzer
{
    private const string LogPrefix = $"[{nameof(DkpSpentAnalyzer)}]";
    private readonly Regex _findDigits = FindDigitsRegex();
    private readonly DelimiterStringSanitizer _sanitizer = new();

    public IEnumerable<DkpEntry> ExtractDkpSpentInfo(string messageFromSender, EqChannel channel, DateTime timestamp, string messageSender)
    {
        Log.Debug($"{LogPrefix} Extracting DKP info from message: {messageFromSender}");

        // [Thu Feb 22 23:27:00 2024] Genoo tells the raid,  '::: Belt of the Pine ::: huggin 3 SPENT'
        // [Sun Mar 17 21:40:50 2024] You tell your raid, ':::High Quality Raiment::: Coyote 1 DKPSPENT'
        // [Thu Feb 22 23:27:00 2024] Genoo tells the raid,  ' :::Belt of the Pine::: Coyote 1 | huggin 3 | Columbia 5 SPENT'
        messageFromSender = _sanitizer.SanitizeDelimiterString(messageFromSender);

        string[] messageParts = messageFromSender.Split(Constants.AttendanceDelimiter);
        if (messageParts.Length != 3)
        {
            Log.Warning($"{LogPrefix} Unable to extract pieces from DkpEntry - not enough messageParts: {messageFromSender}");
            yield return new DkpEntry
            {
                Timestamp = timestamp,
                RawLogLine = messageFromSender,
                Channel = channel,
                Auctioneer = messageSender,
                PossibleError = PossibleError.MalformedDkpSpentLine
            };
        }

        string itemName = messageParts[1].Trim();

        string afterItemSection = messageParts[2];
        string[] characterSpents = afterItemSection.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (characterSpents.Length == 0)
        {
            Log.Warning($"{LogPrefix} Unable to get character(s) and their DKP spent values: {messageFromSender}");
            yield return new DkpEntry
            {
                Timestamp = timestamp,
                RawLogLine = messageFromSender,
                Channel = channel,
                Auctioneer = messageSender,
                PossibleError = PossibleError.MalformedDkpSpentLine
            };
        }

        foreach (string characterDkpSpent in characterSpents)
        {
            string[] characterSpentParts = characterDkpSpent.Split(' ', StringSplitOptions.TrimEntries);
            if (characterSpentParts.Length < 2)
            {
                Log.Warning($"{LogPrefix} Unable to get a character's name and spent value: {messageFromSender}");
                continue;
            }

            string characterName = characterSpentParts[0];
            int dkpAmount = GetDkpAmount(characterSpentParts[1]);

            if (dkpAmount < 0)
            {
                Log.Warning($"{LogPrefix} Unable to extract DKP amount from DkpEntry: {messageFromSender}");
                yield return new()
                {
                    CharacterName = ProcessName(characterName),
                    Item = itemName,
                    Timestamp = timestamp,
                    RawLogLine = messageFromSender,
                    Auctioneer = messageSender,
                    Channel = channel,
                    DkpSpent = 0,
                    PossibleError = PossibleError.ZeroDkp
                };
            }
            else
            {
                DkpEntry dkpEntry = new()
                {
                    CharacterName = ProcessName(characterName),
                    Item = itemName,
                    Timestamp = timestamp,
                    RawLogLine = messageFromSender,
                    Auctioneer = messageSender,
                    Channel = channel,
                    DkpSpent = dkpAmount
                };

                Log.Trace($"{LogPrefix} Parsed DKP entry: {dkpEntry}");
                yield return dkpEntry;
            }
        }
    }

    [GeneratedRegex("\\d+", RegexOptions.Compiled)]
    private static partial Regex FindDigitsRegex();

    private string GetDigits(string endText)
    {
        Match m = _findDigits.Match(endText);
        return m.Value;
    }

    private int GetDkpAmount(string text)
    {
        // Get digits, since it must be assumed that the auctioneer will add extraneous characters such as '-' and 'alt'.
        string dkpNumber = GetDigits(text);
        if (string.IsNullOrWhiteSpace(dkpNumber))
            return -1;

        int.TryParse(dkpNumber, out int dkpAmount);
        if (dkpAmount == 0)
            return -1;

        return dkpAmount;
    }

    private string ProcessName(string rawName)
    {
        string trimmedName = rawName.Trim();
        if (trimmedName == Constants.Rot)
            return trimmedName;

        int indexOfAlt = trimmedName.IndexOf(Constants.AltBracket);

        trimmedName = trimmedName.Replace(Constants.AltBracket, "").Trim().NormalizeName();
        if (indexOfAlt > 0)
            Log.Debug($"{LogPrefix} Removed {Constants.AltBracket} from winner setting.  Was: {rawName}, now: {trimmedName}.");

        return trimmedName;
    }
}
