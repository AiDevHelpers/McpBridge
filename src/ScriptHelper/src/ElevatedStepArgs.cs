namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>Splits the tokens the elevated copy receives into the setup step and the person's yes in chat.</summary>
public static class ElevatedStepArgs
{
    public const string ApprovedInChat = "--approved-in-chat";

    /// <summary>
    /// Every step consumes the flag except approve, which needs it to take the in-chat path. Without it approve falls back to the
    /// console question, which the elevated copy always refuses.
    /// </summary>
    /// <summary>
    /// For a setup step run in a process that is already elevated (a script the broker runs): the steps to execute, and whether register
    /// still asks on the console. The person's yes in chat replaces that question, so it is skipped when the flag was given.
    /// </summary>
    public static (string[] Steps, bool ConfirmRegister) ForRunningElevated(IEnumerable<string> tokens)
    {
        var (steps, approved) = Split(tokens);
        return (steps, !approved);
    }

    public static (string[] Steps, bool ApprovedInChat) Split(IEnumerable<string> tokens)
    {
        var steps = tokens.ToList();
        var approved = steps.Contains(ApprovedInChat);
        if (steps.Count == 0 || (steps[0] != "approve" && steps[0] != "approve-all"))
        {
            steps.Remove(ApprovedInChat);
        }

        return ([.. steps], approved);
    }
}
