using AiDevHelpers.Installers.Vs2026.Core;
using Microsoft.VisualStudio.Shell.Interop;

namespace AiDevHelpers.Installers.Vs2026.Installer;

/// <summary>Writes the status feed to the Visual Studio status bar. Must be used on the UI thread.</summary>
internal sealed class StatusbarTextSink : IStatusTextSink
{
    private readonly IVsStatusbar _statusbar;

    public StatusbarTextSink(IVsStatusbar statusbar) => _statusbar = statusbar;

    public void SetText(string text) => _statusbar.SetText(text);

    public void Freeze() => _statusbar.FreezeOutput(1);

    public void Release() => _statusbar.FreezeOutput(0);
}
