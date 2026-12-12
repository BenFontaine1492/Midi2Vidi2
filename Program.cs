using System.Globalization;
using Midi2Vidi.Gui;
using Midi2Vidi.Rendering;

// Starts the GUI in the browser (`make startup` or `dotnet run`). Everything is done from there.

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

try
{
    await GuiServer.RunAsync(ProjectPaths.FindProjectDirectory(), GuiServer.DefaultPort);
    return 0;
}
catch (Exception exception)
{
    foreach (var line in RenderPipeline.DescribeError(exception))
    {
        Console.Error.WriteLine(line);
    }

    return 1;
}
