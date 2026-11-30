using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace HouseChat.Ui;

/// <summary>
/// The render mode of the interactive islands inside otherwise static pages (composer, reactions, live chat, join sheet,
/// home page record, profile). The web host uses Interactive Server; the MAUI shell sets it to null, where every component
/// is interactive already.
/// </summary>
public static class Islands
{
    public static IComponentRenderMode? Mode { get; set; } = RenderMode.InteractiveServer;
}
