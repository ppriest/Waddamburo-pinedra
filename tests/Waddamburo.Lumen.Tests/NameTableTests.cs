using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Lumen.Tests;

public sealed class NameTableTests
{
    [Fact]
    public void HoldsAndListsWhatADictionaryDoes()
    {
        var random = new Random(1);
        var names = new NameTable<Avm1Value>();
        var expected = new Dictionary<string, Avm1Value>(StringComparer.Ordinal);
        for (var step = 0; step < 20_000; step++)
        {
            // Few names, so that they are added, changed and removed often; new strings, so that none is the same object.
            var name = new string((char)('a' + random.Next(3)), random.Next(12)) + random.Next(8);
            Avm1Value value = step;
            switch (random.Next(5))
            {
                case 0:
                    Assert.Equal(expected.Remove(name), names.Remove(name));
                    break;
                case 1:
                    Assert.Equal(expected.TryAdd(name, value), names.TryAdd(name, value));
                    break;
                case 2 when random.Next(500) == 0:
                    expected.Clear();
                    names.Clear();
                    break;
                default:
                    expected[name] = names[name] = value;
                    break;
            }
            Assert.Equal(expected.Count, names.Count);
            Assert.Equal(expected.TryGetValue(name, out var wanted), names.TryGetValue(name, out var found));
            Assert.Equal(wanted.Boxed, found.Boxed);
            if (step % 100 == 0)
                Assert.Equal(expected.Select(static pair => (pair.Key, pair.Value.Boxed)), names.Select(static pair => (pair.Key, pair.Value.Boxed)));
        }
    }

    [Fact]
    public void AnEmptyOneHasNothing()
    {
        var names = new NameTable<Avm1Value>();
        Assert.False(names.ContainsKey(""));
        Assert.False(names.Remove("a"));
        Assert.Empty(names);
        names[""] = 1d;
        Assert.True(names.ContainsKey(""));
        Assert.Throws<KeyNotFoundException>(() => { _ = names["a"]; });
        Assert.Throws<ArgumentException>(() => names.Add("", 2d));
    }
}
