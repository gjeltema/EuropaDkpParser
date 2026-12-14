// -----------------------------------------------------------------------
// CharacterDeathAnalyzer.cs Copyright 2026 Craig Gjeltema
// -----------------------------------------------------------------------

namespace DkpParser.Parsers;

using Gjeltema.Logging;

public sealed class CharacterDeathAnalyzer
{
    private const string LogPrefix = $"[{nameof(CharacterDeathAnalyzer)}]";

    public static void AnalyzeCharacterDeathEntries(string characterName, string bossName, ICollection<EqLogFile> logFiles)
    {
        // Check for death message
        // if none, check for last combat entry of character
        // Analyze CH channel
        // note seconds since last heal
        // Show total damage taken leading up to death from last CH

        EqLogEntry slainEntry = GetSlainEntry(characterName, logFiles);
        if (slainEntry == null)
        {
            Log.Warning($"{LogPrefix} Unable to find a slain entry or appropriate last sign of life for {characterName}.  Ending death analysis.");
            return;
        }

        AnalyzeChChannel(characterName, slainEntry, logFiles );

        AnalyzeHeals(characterName, slainEntry, logFiles );
    }

    private static void AnalyzeHeals(string characterName, EqLogEntry slainEntry, ICollection<EqLogFile> logFiles)
    {
       


    }

    private static void AnalyzeChChannel(string characterName, EqLogEntry slainEntry, ICollection<EqLogFile> logFiles)
    {
        List<CHMacro> chCasts = [];
        DateTime minTimestamp = slainEntry.Timestamp.AddMinutes(-1);
        IEnumerable<EqLogEntry> messages = from EqLogFile logFile in logFiles
                                           from EqLogEntry logEntry in logFile.LogEntries
                                           where minTimestamp < logEntry.Timestamp && logEntry.Timestamp <= slainEntry.Timestamp
                                           orderby logEntry.Timestamp
                                           select logEntry;

        foreach (EqLogEntry chLogEntry in messages)
        {
            CHMacroId id = GetMacroId(chLogEntry.LogLine);

            if (chLogEntry.LogLine.Contains(Constants.BeginsCastSpell))
            {
                string casterName = chLogEntry.LogLine[0..(chLogEntry.LogLine.IndexOf(Constants.BeginsCastSpell) - 1)].Trim();
                CHMacro associatedChMacro = chCasts
                    .Where(t => t.StartMacro != null && chLogEntry.Timestamp.AddSeconds(-1) <= t.StartMacro.Timestamp && t.StartMacro.Timestamp <= chLogEntry.Timestamp.AddSeconds(1))
                    .FirstOrDefault(x => casterName.Equals(x.CasterName));
                if (associatedChMacro == null)
                {
                    chCasts.Add(new CHMacro
                    {
                        CasterName = casterName,
                        BeginCast = chLogEntry,
                    });
                }
                else
                {
                    associatedChMacro.BeginCast = chLogEntry;
                }
            }
            else if (id != CHMacroId.None && chLogEntry.LogLine.Contains("HEAL NOW", StringComparison.OrdinalIgnoreCase))
            {
                string casterName = chLogEntry.LogLine[0..(chLogEntry.LogLine.IndexOf(' ') - 1)].Trim();
                CHMacro associatedChMacro = chCasts
                    .Where(t => t.StartMacro != null && chLogEntry.Timestamp.AddSeconds(-5) <= t.StartMacro.Timestamp && t.StartMacro.Timestamp <= chLogEntry.Timestamp.AddSeconds(-1))
                    .FirstOrDefault(x => casterName.Equals(x.CasterName));
                if (associatedChMacro == null)
                {
                    Log.Debug($"{LogPrefix} Could not find a matching start for macro for HEAL NOW message: {chLogEntry.LogLine}");
                }
                else
                {
                    associatedChMacro.PromptForNextMacro = chLogEntry;
                }
            }
            else if (id != CHMacroId.None)
            {
                string casterName = chLogEntry.LogLine[0..(chLogEntry.LogLine.IndexOf(' ') - 1)].Trim();
                CHMacro associatedChMacro = chCasts
                    .Where(t => t.BeginCast != null && chLogEntry.Timestamp.AddSeconds(-1) <= t.BeginCast.Timestamp && t.BeginCast.Timestamp <= chLogEntry.Timestamp.AddSeconds(1))
                    .FirstOrDefault(x => casterName.Equals(x.CasterName));
                if(associatedChMacro == null)
                {
                    chCasts.Add(new CHMacro
                    {
                        CasterName = casterName,
                        StartMacro = chLogEntry,
                        CasterId = id,
                    });
                }
                else
                {
                    associatedChMacro.BeginCast = chLogEntry;
                    associatedChMacro.CasterId = id;
                }
            }
            else if(chLogEntry.LogLine.Contains(Constants.InterruptedOther))
            {
                string casterName = chLogEntry.LogLine[0..(chLogEntry.LogLine.IndexOf('\'') - 1)].Trim();
                CHMacro associatedChMacro = chCasts
                    .Where(t => t.StartMacro != null && chLogEntry.Timestamp.AddSeconds(-10) <= t.StartMacro.Timestamp && t.StartMacro.Timestamp <= chLogEntry.Timestamp)
                    .Where(x => casterName.Equals(x.CasterName))
                    .MaxBy(x => x.StartMacro.Timestamp);
                if (associatedChMacro != null)
                {
                    associatedChMacro.CHInterrupted = chLogEntry; 
                }
            }
            else if(chLogEntry.LogLine.Equals(Constants.CompletelyHealedYou) || chLogEntry.LogLine.Equals(Constants.CompletelyHealed))
            {
                CHMacro associatedBeginCast = chCasts
                    .FirstOrDefault(t => t.BeginCast != null && chLogEntry.Timestamp.AddSeconds(-10) <= t.BeginCast.Timestamp && t.BeginCast.Timestamp <= chLogEntry.Timestamp.AddSeconds(-9));
                associatedBeginCast ??= chCasts
                        .FirstOrDefault(t => t.StartMacro != null && chLogEntry.Timestamp.AddSeconds(-11) <= t.StartMacro.Timestamp && t.StartMacro.Timestamp <= chLogEntry.Timestamp.AddSeconds(-9));
                associatedBeginCast?.CHLanded = chLogEntry;
            }
        }

        CHMacroId maxId = chCasts.Max(x => x.CasterId);
        CHMacro previousCaster = chCasts.FirstOrDefault();
        foreach (CHMacro currentCaster in chCasts.Skip(1))
        {
            CHMacroId nextId = GetNext(previousCaster.CasterId, maxId);
            if(nextId == CHMacroId.None)
            {
                previousCaster = currentCaster;
                continue;
            }

            if(currentCaster.CasterId == nextId)
            {
                // Analyze to annotate time in between
            }
            else
            {
                //var possibleChCasts = chCasts.Where(x => (currentCaster.BeginCast != null && currentCaster.BeginCast.Timestamp < x.BeginCast.Timestamp) )
            }

            previousCaster = currentCaster;
        }

    }

    private static EqLogEntry GetSlainEntry(string characterName, ICollection<EqLogFile> logFiles)
    {
        string characterSlainMessage = characterName.Equals("YOU", StringComparison.OrdinalIgnoreCase)
            ? Constants.SlainYou
            : $"{characterName}{Constants.Slain}";

        EqLogEntry maxSlainEntry = (from EqLogFile logFile in logFiles
                                    from EqLogEntry logEntry in logFile.LogEntries
                                    where logEntry.LogLine.StartsWith(characterSlainMessage)
                                    select logEntry)
                                    .MaxBy(x => x.Timestamp);
        if(maxSlainEntry != null )
            return maxSlainEntry;

        string characterGetsHit = $" hits {characterName} for ";
        EqLogEntry lastHitEntry = (from EqLogFile logFile in logFiles
                                    from EqLogEntry logEntry in logFile.LogEntries
                                    where logEntry.LogLine.Contains(characterGetsHit, StringComparison.OrdinalIgnoreCase)
                                    select logEntry)
                                    .MaxBy(x => x.Timestamp);

        return lastHitEntry;
    }

    private static CHMacroId GetNext(CHMacroId current, CHMacroId maxId)
    {
        if (current != CHMacroId.None && current == maxId)
            return CHMacroId.A;

        return current switch
        {
            CHMacroId.A => CHMacroId.B,
            CHMacroId.B => CHMacroId.C,
            CHMacroId.C => CHMacroId.D,
            CHMacroId.D => CHMacroId.E,
            CHMacroId.E => CHMacroId.F,
            CHMacroId.F => CHMacroId.G,
            CHMacroId.G => CHMacroId.H,
            CHMacroId.H => CHMacroId.I,
            CHMacroId.I => CHMacroId.J,
            CHMacroId.J => CHMacroId.K,
            CHMacroId.K => CHMacroId.L,
            CHMacroId.L => CHMacroId.A,
            _ => CHMacroId.None,
        };
    }

    private static CHMacroId GetMacroId(string logLine)
    {
        if (logLine.Contains("AAA"))
            return CHMacroId.A;
        else if (logLine.Contains("BBB"))
            return CHMacroId.B;
        else if (logLine.Contains("CCC"))
            return CHMacroId.C;
        else if (logLine.Contains("DDD"))
            return CHMacroId.D;
        else if (logLine.Contains("EEE"))
            return CHMacroId.E;
        else if (logLine.Contains("FFF"))
            return CHMacroId.F;
        else if (logLine.Contains("GGG"))
            return CHMacroId.G;
        else if (logLine.Contains("HHH"))
            return CHMacroId.H;
        else if (logLine.Contains("III"))
            return CHMacroId.I;
        else if (logLine.Contains("JJJ"))
            return CHMacroId.J;
        else if (logLine.Contains("KKK"))
            return CHMacroId.K;
        else if (logLine.Contains("LLL"))
            return CHMacroId.L;
        return CHMacroId.None;
    }

    private sealed class CHMacro
    {
        private static readonly EqLogEntry Empty = new()
        {
            Channel = EqChannel.None,
            EntryType = LogEntryType.Unknown,
            ErrorType = PossibleError.None,
            LogLine = string.Empty,
            Timestamp = DateTime.MinValue,
            Visited = false
        };
        public string CasterName { get; set; } = string.Empty;
        public CHMacroId CasterId { get; set; } = CHMacroId.None;
        public EqLogEntry StartMacro { get; set; } = Empty;
        public EqLogEntry PromptForNextMacro { get; set; } = Empty;
        public EqLogEntry BeginCast { get; set; } = Empty;
        public EqLogEntry CHLanded { get; set; } = Empty;
        public EqLogEntry CHInterrupted { get; set; } = Empty;
    }

    private enum CHMacroId : short
    {
        None,
        A,
        B,
        C,
        D,
        E,
        F,
        G,
        H,
        I,
        J,
        K,
        L            
    }
}
