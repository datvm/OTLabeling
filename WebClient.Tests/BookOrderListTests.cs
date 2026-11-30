using WebClient.Data;
using Xunit;

namespace WebClient.Tests;

public sealed class BookOrderListTests
{
    static readonly BibleBookRow Genesis = Ot(1, "GEN", "Genesis");
    static readonly BibleBookRow Psalms = Ot(19, "PSA", "Psalms");
    static readonly BibleBookRow Matthew = Nt(40, "MAT", "Matthew");
    static readonly BibleBookRow Revelation = Nt(66, "REV", "Revelation");

    [Fact]
    public void English_KeepsChosenOrder()
    {
        var english = new[] { Genesis, Psalms, Matthew, Revelation };

        var books = BookOrderList.WithEnglishNtFallback(english, english);

        Assert.Equal(["GEN", "PSA", "MAT", "REV"], books.Select(book => book.Code));
    }

    [Fact]
    public void HebrewWithoutNt_AppendsEnglishNtOrder()
    {
        var hebrew = new[] { Genesis, Psalms };
        var english = new[] { Genesis, Psalms, Matthew, Revelation };

        var books = BookOrderList.WithEnglishNtFallback(hebrew, english);

        Assert.Equal(["GEN", "PSA", "MAT", "REV"], books.Select(book => book.Code));
    }

    [Fact]
    public void GreekWithNt_DoesNotAppendEnglish()
    {
        var greek = new[] { Genesis, Matthew, Revelation, Psalms };
        var english = new[] { Genesis, Psalms, Matthew, Revelation };

        var books = BookOrderList.WithEnglishNtFallback(greek, english);

        Assert.Equal(["GEN", "MAT", "REV", "PSA"], books.Select(book => book.Code));
    }

    static BibleBookRow Ot(int id, string code, string name) => new()
    {
        Id = id,
        Code = code,
        Name = name,
        Testament = BibleBookRow.OldTestament,
    };

    static BibleBookRow Nt(int id, string code, string name) => new()
    {
        Id = id,
        Code = code,
        Name = name,
        Testament = BibleBookRow.NewTestament,
    };
}
