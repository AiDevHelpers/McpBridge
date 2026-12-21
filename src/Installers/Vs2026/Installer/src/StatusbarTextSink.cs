using AiDevHelpers.Installers.Vs2026.Core;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace AiDevHelpers.Installers.Vs2026.Installer;

/// <summary>Writes the status feed to the Visual Studio status bar. Every member must run on the UI thread.</summary>
internal sealed class StatusbarTextSink : IStatusTextSink
{
    private readonly IVsStatusbar _statusbar;

    public StatusbarTextSink(IVsStatusbar statusbar)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _statusbar = statusbar;
    }

    public void SetText(string text)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _ = _statusbar.SetText(text);
    }

    public void Freeze()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _ = _statusbar.FreezeOutput(1);
    }

    public void Release()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _ = _statusbar.FreezeOutput(0);
    }
}
