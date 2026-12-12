using AiDevHelpers.Helpers.CodeIndexHelper;

try
{
    return EvalRunner.Run(args, Console.Out);
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    if (!Console.IsInputRedirected)
    {
        Console.Error.WriteLine(EvalRunner.PressEnterPrompt);
        Console.ReadLine();
    }

    return 1;
}
