using System.Buffers.Binary;
using System.Text.Json;
using Avalonia.Platform;
using OpenRevelare.Gui.Services;
using OpenRevelare.Gui.Views;
using Xunit;

namespace OpenRevelare.Tests;

public sealed class CanisterCatalogTests
{
    [Fact]
    public void Bundled_canisters_have_distinct_ids_and_embedded_artwork()
    {
        var loader = new StandardAssetLoader(typeof(CanisterCatalog).Assembly);
        Stream Open(string file) => loader.Open(new Uri($"avares://OpenRevelare/Assets/canisters/{file}"));
        using var index = Open("index.json");
        using var document = JsonDocument.Parse(index);
        var items = document.RootElement.GetProperty("items").Deserialize<CanisterCatalog.Stock[]>(
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(items.Length, items.Select(i => i.Id).Distinct().Count());
        // Legacy projects store these 135 IDs, including two ROSFILM labels
        // that also have namesakes from a different manufacturer.
        Assert.Equal("ROSFILM AHU5207", items.Single(i => i.Id == "cmuqjd11gm9jl").DisplayName);
        Assert.Equal("ROSFILM AHU5213", items.Single(i => i.Id == "cmuqjd12638js").DisplayName);
        var cartridges = items.Where(i => i.Tags.Contains("135")).ToArray();
        Assert.Contains(cartridges, i => i.DisplayName == "Ilford XP2 Super" && i.Matches("mono-negative", "135")
            && i.Tags.Contains("C-41"));
        var medium = items.Where(i => i.Tags.Contains("120")).ToArray();
        Assert.Contains(medium, i => i.Id == "cmuqixl5uwa84"); // Existing Gold 200 projects.
        Assert.Contains(medium, i => i.Id == "cmurap20nnmu7" && i.Matches("color-positive", "120"));
        Assert.Equal(medium.Length, medium.DistinctBy(i => i.DisplayName, StringComparer.OrdinalIgnoreCase).Count());

        var illustrated = document.RootElement.GetProperty("items").EnumerateArray()
            .Where(row => row.TryGetProperty("artwork", out var art) && art.GetString() == "AI Pixel")
            .Select(row => row.GetProperty("id").GetString()).ToHashSet();
        Assert.Contains("cmuqjd11gm9jl", illustrated);
        Assert.Contains("cmuqjd12638js", illustrated);

        foreach (var stock in items)
        {
            using var artwork = Open(Path.GetFileName(stock.Original));
            bool isMedium = stock.Tags.Contains("120");
            if (!isMedium && !illustrated.Contains(stock.Id)) continue;
            Assert.NotEmpty(stock.TypeKey);
            Assert.True(stock.Attrs.Iso > 0);
            Assert.True(stock.Matches(stock.TypeKey, isMedium ? "120" : "135"));
            Assert.False(stock.Matches(stock.TypeKey, isMedium ? "135" : "120"));
            Assert.NotEmpty(stock.Notes);
            if (!illustrated.Contains(stock.Id)) continue;
            byte[] header = new byte[26];
            artwork.ReadExactly(header);
            Assert.Equal(2720, BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(16)));
            Assert.Equal(4096, BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(20)));
            Assert.Equal(6, header[25]); // PNG truecolour with alpha.
        }

        var xp2 = medium.Single(i => i.DisplayName == "Ilford XP2 Super");
        Assert.True(xp2.Matches("mono-negative", "120"));
        Assert.False(xp2.Matches("color-negative", "120"));
        Assert.True(RollInfoPicker.Entry.ForStock(xp2).Matches(["Ilford", "400", "C-41"]));
    }
}
