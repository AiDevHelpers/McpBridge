namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>Splits the tokens the elevated copy receives into the setup step and the person's yes in chat.</summary>
public static class ElevatedStepArgs
{
    public const string ApprovedInChat = "--approved-in-chat";

    /// <summary>
    /// Every step consumes the flag except approve, which needs it to take the in-chat path. Without it approve falls back to the
    /// console question, which the elevated copy always refuses.
    /// </summary>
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
