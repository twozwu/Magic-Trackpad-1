namespace Setup;

/// <summary>
/// Replaces a folder so that the earlier one can be put back. The new files are made ready beside it first,
/// so the programs are only missing for the moment between two renames.
/// </summary>
internal sealed class FolderSwap
{
    private readonly string _target, _old;
    public string Fresh { get; }
    /// <summary>Whether there was something to put back.</summary>
    public bool Replaces { get; }

    public FolderSwap(string target)
    {
        (_target, _old, Fresh) = (target, target + "-Old", target + "-New");
        // An earlier attempt may have been cut off, for example by a power failure.
        if (!Directory.Exists(_target) && Directory.Exists(_old)) Directory.Move(_old, _target);
        foreach (var left in new[] { _old, Fresh }) if (Directory.Exists(left)) Directory.Delete(left, true);
        Replaces = Directory.Exists(_target);
        Directory.CreateDirectory(Fresh);
    }

    public void Swap()
    {
        if (Replaces) Move(_target, _old);
        Move(Fresh, _target);
    }

    /// <summary>Also right when Swap did nothing or only half.</summary>
    public void Undo()
    {
        if (Directory.Exists(_old))
        {
            if (Directory.Exists(_target)) Directory.Delete(_target, true);
            Move(_old, _target);
        }
        if (Replaces && Directory.Exists(Fresh)) Directory.Delete(Fresh, true);
    }

    /// <summary>What cannot be deleted now is deleted the next time.</summary>
    public void Finish()
    {
        try { if (Directory.Exists(_old)) Directory.Delete(_old, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Virus scanners may hold new files for a moment.</summary>
    private static void Move(string from, string to)
    {
        for (int i = 0; ; i++)
        {
            try { Directory.Move(from, to); return; }
            catch (Exception e) when (i < 20 && (e is IOException or UnauthorizedAccessException)) { Thread.Sleep(250); }
        }
    }
}
