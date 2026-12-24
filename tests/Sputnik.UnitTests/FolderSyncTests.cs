using System.IO;
using System.Text.Json.Nodes;
using Xunit;

namespace Sputnik.UnitTests;

public sealed class FolderSyncTests : IDisposable
{
    private readonly string tempDir = Path.Combine(Path.GetTempPath(), "sputnik-sync-" + Guid.NewGuid().ToString("N"));

    public FolderSyncTests() => Directory.CreateDirectory(tempDir);

    public void Dispose()
    {
        if (Directory.Exists(tempDir))
            Directory.Delete(tempDir, true);
    }

    [Fact]
    public void Canonical_SortsObjectKeysDeterministically()
    {
        var a = JsonNode.Parse("{\"b\":1,\"a\":{\"y\":2,\"x\":3}}");
        var b = JsonNode.Parse("{\"a\":{\"x\":3,\"y\":2},\"b\":1}");

        Assert.Equal(FolderSync.Canonical(a), FolderSync.Canonical(b));
    }

    [Fact]
    public void Canonical_HasIdenticalBytesOnFrameworkAndModernWindows()
    {
        // Keep this vector in sync with tests/legacy-smoke/Functional.cs.
        var sample = new JsonObject { ["b"] = 1, ["a"] = "Ж+<\"&👋\n" };
        Assert.Equal("""{"a":"\u0416\u002B\u003C\u0022\u0026\uD83D\uDC4B\n","b":1}""", FolderSync.Canonical(sample));
    }

    [Fact]
    public void Merge_PreservesOfflineDeletionAndCreatesConflictCopyOnConcurrentEdit()
    {
        string dirA = Path.Combine(tempDir, "device-a");
        string dirB = Path.Combine(tempDir, "device-b");
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);

        var syncA = new FolderSync(dirA);
        var syncB = new FolderSync(dirB);

        var task1 = new JsonObject { ["id"] = "t1", ["title"] = "Original", ["done"] = false };
        var task2 = new JsonObject { ["id"] = "t2", ["title"] = "Will delete", ["done"] = false };

        var localA = new JsonObject { ["tasks:t1"] = task1.DeepClone(), ["tasks:t2"] = task2.DeepClone() };
        var stateA1 = syncA.Merge("default", localA, []);
        FeatureFiles.Write(dirA, "sync-state-default.json", stateA1);

        var stateB1 = syncB.Merge("default", new JsonObject(), [stateA1]);
        FeatureFiles.Write(dirB, "sync-state-default.json", stateB1);

        // Device A edits t1 and deletes t2
        var editedA = new JsonObject { ["id"] = "t1", ["title"] = "Edited on A", ["done"] = false };
        var stateA2 = syncA.Merge("default", new JsonObject { ["tasks:t1"] = editedA }, []);
        FeatureFiles.Write(dirA, "sync-state-default.json", stateA2);

        // Device B concurrently edits t1 while still holding t2
        var editedB = new JsonObject { ["id"] = "t1", ["title"] = "Edited on B", ["done"] = true };
        var mergedB = syncB.Merge("default", new JsonObject { ["tasks:t1"] = editedB, ["tasks:t2"] = task2.DeepClone() }, [stateA2]);

        var records = mergedB["records"]!.AsObject();
        // t2 deletion from A dominates B's untouched copy
        Assert.Null(records["tasks:t2"]!["value"]);
        // Concurrent edit of t1 preserves both versions via a conflict copy
        Assert.Contains(records, kv => kv.Key.StartsWith("tasks:t1-conflict-", StringComparison.Ordinal));
    }

    [Fact]
    public void ValidateState_RejectsInvalidFormatOrDeviceId()
    {
        var invalid = new JsonObject
        {
            ["format"] = "wrong.format",
            ["device"] = "not-a-guid",
            ["records"] = new JsonObject()
        };

        Assert.Throws<InvalidDataException>(() => FolderSync.ValidateState(invalid));
    }
}
