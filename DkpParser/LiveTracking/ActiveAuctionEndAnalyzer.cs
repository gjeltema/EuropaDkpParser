// -----------------------------------------------------------------------
// ActiveAuctionEndAnalyzer.cs Copyright 2025 Craig Gjeltema
// -----------------------------------------------------------------------

namespace DkpParser.LiveTracking;

using Gjeltema.Logging;

internal sealed class ActiveAuctionEndAnalyzer
{
    private const string LogPrefix = $"[{nameof(ActiveAuctionEndAnalyzer)}]";
    private readonly DkpSpentAnalyzer _dkpSpentAnalyzer;

    public ActiveAuctionEndAnalyzer()
    {
        _dkpSpentAnalyzer = new();
    }

    public ICollection<LiveSpentCall> GetSpentCall(string messageFromPlayer, EqChannel channel, DateTime timestamp, string messageSenderName)
    {
        if (!messageFromPlayer.Contains(Constants.PossibleErrorDelimiter))
            return [];

        if (messageFromPlayer.EndsWith(Constants.RollWin))
        {
            // $"{channel} :::{itemLink}::: {spentCall.Winner} rolled {spentCall.DkpSpent} WINS"
            string[] parts = messageFromPlayer.Split(Constants.AttendanceDelimiter, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 3)
            {
                Log.Warning($"{LogPrefix} {nameof(messageFromPlayer)} is not properly formatted, it has more than 3 ::: separated parts: {messageFromPlayer}");
                return [];
            }

            string itemName = parts[1].Trim();
            string[] remainingParts = parts[2].Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (remainingParts.Length == 0)
            {
                Log.Warning($"{LogPrefix} {nameof(messageFromPlayer)} is not properly formatted, it has no winners noted: {messageFromPlayer}");
                return [];
            }

            ICollection<LiveSpentCall> winCalls = [];
            foreach (string characterWin in remainingParts)
            {
                string[] characterSpentParts = characterWin.Split(' ', StringSplitOptions.TrimEntries);
                if (characterSpentParts.Length < 2)
                {
                    Log.Warning($"{LogPrefix} Unable to get a character's name and winning bid: {messageFromPlayer}");
                    continue;
                }

                string winner = characterSpentParts[0].Trim();
                string winningRollString = characterSpentParts[1].Trim();
                if (!int.TryParse(winningRollString, out int winningRoll))
                {
                    Log.Warning($"{LogPrefix} Unable to get the winning roll from WINS call from: {messageFromPlayer}");
                    continue;
                }

                winCalls.Add(new LiveSpentCall
                {
                    Timestamp = timestamp,
                    Channel = channel,
                    ItemName = itemName,
                    DkpSpent = winningRoll,
                    Winner = winner,
                    IsRemoveCall = false
                });
            }

            return winCalls;
        }

        bool isRot = messageFromPlayer.Contains(Constants.Rot);
        bool isSpent = messageFromPlayer.Contains(Constants.DkpSpent);
        if (!isSpent && !isRot)
            return [];

        IEnumerable<DkpEntry> dkpEntries = _dkpSpentAnalyzer.ExtractDkpSpentInfo(messageFromPlayer, channel, timestamp, messageSenderName);
        return dkpEntries.Select(x => new LiveSpentCall
        {
            Timestamp = timestamp,
            Channel = channel,
            Auctioneer = x.Auctioneer,
            ItemName = x.Item,
            DkpSpent = x.DkpSpent,
            Winner = x.CharacterName,
            IsRemoveCall = messageFromPlayer.Contains(" " + Constants.Remove)
        }).ToList();
    }
}
