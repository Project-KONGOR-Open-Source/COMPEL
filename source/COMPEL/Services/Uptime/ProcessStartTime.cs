namespace COMPEL.Services.Uptime;

/// <summary>
///     Reads a process's start time in a form that every process reading it agrees on, so a process number and its start time name one process even once the number is reused.
/// </summary>
public static class ProcessStartTime
{
    /// <summary>
    ///     The start time of the process: the UTC ticks of its start on Windows, and the start time field of its "/proc" status line on Linux.
    ///     Returns <see langword="null"/> when the process has gone or its start time cannot be read.
    /// </summary>
    public static long? Of(int processID)
    {
        try
        {
            // ".NET" Works A Linux Start Time Out From A Boot Time Each Process Computes For Itself, So Two Processes Could Read One Process Differently; The Kernel's Own Field Reads The Same For Every Process
            if (OperatingSystem.IsLinux())
                return FromStatLine(File.ReadAllText($"/proc/{processID}/stat"));

            using Process process = Process.GetProcessById(processID);

            return process.HasExited ? null : process.StartTime.ToUniversalTime().Ticks;
        }

        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    ///     The start time field of a "/proc/[pid]/stat" line, or <see langword="null"/> for a malformed line.
    /// </summary>
    internal static long? FromStatLine(string line)
    {
        // The Process Name, The Second Field, May Hold Spaces And Brackets, So The Fields Are Counted From After The Line's Last ")", Where The Third Begins
        int nameEnd = line.LastIndexOf(')');

        if (nameEnd < 0)
            return null;

        string[] fields = line[(nameEnd + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);

        // The Start Time Is The Twenty-Second Field, Counted Here From The Third
        const int startTimeIndex = 22 - 3;

        if (fields.Length <= startTimeIndex)
            return null;

        return long.TryParse(fields[startTimeIndex], NumberStyles.None, CultureInfo.InvariantCulture, out long startTime) ? startTime : null;
    }
}
