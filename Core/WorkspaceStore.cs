using System.IO;
using System.Text;
using System.Text.Json.Nodes;

namespace Sputnik;

internal sealed class WorkspaceStore(string directory)
{
    internal string Directory => directory;
    internal string WorkspacePath => Path.Combine(directory, "workspace.json");
    internal string ModelSettingsPath => Path.Combine(directory, "model.json");
    internal string PreviewDirectory => Path.Combine(directory, "preview");
    internal string PetsDirectory => Path.Combine(directory, "pets");
    internal string FaviconsDirectory => Path.Combine(directory, "site-icons");

    internal static JsonNode? ReadJson(string path) =>
        File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) : null;

    internal static void SaveJson(string path, string content)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, content, Encoding.UTF8);
            Compatibility.ReplaceFile(temporary, path);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
        DataTransfer.SyncFor(path);
    }

    internal JsonObject LoadWorkspace() => ReadJson(WorkspacePath) as JsonObject ?? new JsonObject();

    internal void UpdateWorkspace(Action<JsonObject> update)
    {
        var current = LoadWorkspace();
        update(current);
        string json = current.ToJsonString();
        if (json.Length > 8_000_000) throw new InvalidOperationException("Локальные данные слишком велики.");
        SaveJson(WorkspacePath, json);
    }
}
