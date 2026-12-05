using System.IO;
using System.Text.Json.Nodes;
using System.Windows;

namespace Sputnik;

// Remembers the size the user gave each section of the panel window.
internal static class PanelSize
{
    internal static Size? Load(WorkspaceStore files, string section)
    {
        try
        {
            if (files.LoadWorkspace()["panelSizes"] is JsonObject all && all[section] is JsonArray size && size.Count == 2
                && size[0]!.GetValue<double>() is var w and >= 200 and <= 5000 && size[1]!.GetValue<double>() is var h and >= 150 and <= 5000)
                return new Size(w, h);
        }
        catch (Exception error) when (error is InvalidOperationException or FormatException or IOException) { }
        return null;
    }

    internal static void Store(JsonObject workspace, string section, double width, double height)
    {
        if (workspace["panelSizes"] is not JsonObject all)
            workspace["panelSizes"] = all = new JsonObject();
        all[section] = new JsonArray(Math.Round(width), Math.Round(height));
    }
}
