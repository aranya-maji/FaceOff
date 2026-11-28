using FaceOff_Backend.Controllers;
using FaceOff_Backend.Domain;
using FaceOff_Backend.Options;
using FaceOff_Backend.Services.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace FaceOff.Tests;

public sealed class TournamentHistoryTests
{
    [Fact]
    public async Task GetTournamentHistoryAsync_ReturnsEmptyArrayWhenFolderIsEmpty()
    {
        using var fixture = new Fixture();
        Directory.CreateDirectory(Path.Combine(fixture.RootPath, "Tournaments"));

        var history = await fixture.FileStore.GetTournamentHistoryAsync();

        Assert.Empty(history);
    }

    [Fact]
    public async Task GetTournamentHistoryAsync_ReturnsTwoTournamentsNewestFirst()
    {
        using var fixture = new Fixture();
        await fixture.WriteTournamentAsync("older", "2025-01-01T00:00:00Z", "Older topic");
        await fixture.WriteTournamentAsync("newer", "2025-02-01T00:00:00Z", "Newer topic");

        var history = await fixture.FileStore.GetTournamentHistoryAsync();

        Assert.Equal(["newer", "older"], history.Select(item => item.Id));
        Assert.Equal("Newer topic", history[0].Topic);
        Assert.Equal(2, history[0].PlayerCount);
        Assert.Equal(1, history[0].JudgeCount);
    }

    [Fact]
    public async Task GetTournamentHistoryAsync_SkipsCorruptTournamentFolder()
    {
        using var fixture = new Fixture();
        await fixture.WriteTournamentAsync("valid", "2025-01-01T00:00:00Z", "Valid topic");
        var corruptPath = Path.Combine(fixture.RootPath, "Tournaments", "corrupt");
        Directory.CreateDirectory(corruptPath);
        await File.WriteAllTextAsync(Path.Combine(corruptPath, "Setup.json"), "not json");
        await File.WriteAllTextAsync(Path.Combine(corruptPath, "TourneyCharts.json"), "{}");

        var history = await fixture.FileStore.GetTournamentHistoryAsync();

        var item = Assert.Single(history);
        Assert.Equal("valid", item.Id);
    }

    [Fact]
    public async Task TournamentChartWrites_CanRunAlongsideContinuousReaders()
    {
        using var fixture = new Fixture();
        await fixture.WriteTournamentAsync("stress", "2025-01-01T00:00:00Z", "Stress topic");
        var chart = (await fixture.FileStore.GetTournamentStateAsync("stress"))!.Chart!;
        var writing = 1;
        var readersReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readyCount = 0;

        var writer = Task.Run(async () =>
        {
            await readersReady.Task;
            for (var iteration = 0; iteration < 200; iteration++)
            {
                chart.Summary = $"write-{iteration}";
                await fixture.FileStore.WriteTournamentChartAsync("stress", chart);
            }

            Interlocked.Exchange(ref writing, 0);
        });

        var readers = Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            var state = await fixture.FileStore.GetTournamentStateAsync("stress");
            Assert.NotNull(state?.Chart);
            if (Interlocked.Increment(ref readyCount) == 2)
            {
                readersReady.TrySetResult();
            }

            while (Volatile.Read(ref writing) != 0)
            {
                state = await fixture.FileStore.GetTournamentStateAsync("stress");
                Assert.NotNull(state?.Chart);
            }
        }));

        await Task.WhenAll(readers.Append(writer));
    }

    [Fact]
    public async Task GetTournament_Returns404ForMissingTournamentId()
    {
        using var fixture = new Fixture();
        var controller = new TournamentsController(null!, fixture.FileStore, null!, null!);

        var response = await controller.Get("missing", CancellationToken.None);

        Assert.IsType<NotFoundResult>(response.Result);
    }

    private sealed class Fixture : IDisposable
    {
        public string RootPath { get; } = Path.Combine(Path.GetTempPath(), $"FaceOffHistoryTests-{Guid.NewGuid():N}");
        public FileStore FileStore { get; }

        public Fixture()
        {
            Directory.CreateDirectory(RootPath);
            FileStore = new FileStore(
                Options.Create(new StorageOptions { RootPath = RootPath }),
                new TestWebHostEnvironment(RootPath));
        }

        public async Task WriteTournamentAsync(string id, string createdAt, string topic)
        {
            var path = Path.Combine(RootPath, "Tournaments", id);
            Directory.CreateDirectory(path);
            await File.WriteAllTextAsync(Path.Combine(path, "Setup.json"), $$"""
                {
                  "id": "{{id}}",
                  "createdAt": "{{createdAt}}",
                  "topic": "{{topic}}",
                  "players": [{ "name": "Player One" }, { "name": "Player Two" }],
                  "judges": [{ "name": "Judge One" }]
                }
                """);
            await File.WriteAllTextAsync(Path.Combine(path, "TourneyCharts.json"), """
                {
                  "structure": "knockout",
                  "status": "Completed",
                  "champion": "Player One",
                  "rounds": [],
                  "standings": []
                }
                """);
        }

        public void Dispose()
        {
            if (Directory.Exists(RootPath))
            {
                Directory.Delete(RootPath, recursive: true);
            }
        }
    }

    private sealed class TestWebHostEnvironment(string rootPath) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "FaceOff.Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = rootPath;
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ContentRootPath { get; set; } = Path.Combine(rootPath, "Project");
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
