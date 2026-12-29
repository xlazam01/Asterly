namespace Planner.Core.Tests;

public class TestDataTests
{
    [Fact]
    public async Task The_clean_up_waits_for_a_background_read_that_is_still_going()
    {
        var data = new TestData();
        var file = File.OpenRead(Path.Combine(data.WriteCatalogue(), "NGC.csv"));   // opened as File.ReadAllText does: no delete while it reads
        var reader = Task.Run(async () =>
        {
            await Task.Delay(300);
            file.Dispose();
        });

        data.Dispose();

        await reader;
        Assert.False(Directory.Exists(data.Folder));
    }
}
