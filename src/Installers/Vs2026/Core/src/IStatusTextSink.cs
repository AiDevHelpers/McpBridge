namespace AiDevHelpers.Installers.Vs2026.Core;

/// <summary>Where the feed writes its text: the status bar in Visual Studio, a fake in tests.</summary>
public interface IStatusTextSink
{
    /// <summary>Shows the text on the status bar.</summary>
    void SetText(string text);

    /// <summary>Stops Visual Studio from overwriting the text (used for failures).</summary>
    void Freeze();

    /// <summary>Lets Visual Studio write the status bar again.</summary>
    void Release();
}
