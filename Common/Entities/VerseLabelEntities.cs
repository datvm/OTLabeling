namespace Common.Entities;

[Index(nameof(Name), nameof(Subclassifier), IsUnique = true)]
public class VerseTag
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public string Subclassifier { get; set; } = "";
}

[Index(nameof(TagId), nameof(ParentTagId), IsUnique = true)]
[Index(nameof(ParentTagId))]
public class VerseTagParent
{
    public int Id { get; set; }
    public int TagId { get; set; }
    public int ParentTagId { get; set; }
}

[Index(nameof(VerseId), nameof(VerseTagId), IsUnique = true)]
[Index(nameof(VerseId), nameof(TagIndex), IsUnique = true)]
[Index(nameof(VerseTagId), nameof(VerseId))]
public class VerseTagMapping
{
    public int Id { get; set; }
    public int VerseId { get; set; }
    public int VerseTagId { get; set; }
    public int TagIndex { get; set; }
}

[Index(nameof(BookId), nameof(Chapter), IsUnique = true)]
public class ChapterContext
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public int Chapter { get; set; }
    public string SummarySoFar { get; set; } = "";
    public string ImmediateContext { get; set; } = "";
}

public enum TopicKind
{
    Noul,
    Score,
    Choice,
}

public class Topic
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public required string Title { get; set; }
    public required string Question { get; set; }
    public string Note { get; set; } = "";
    public TopicKind Kind { get; set; } = TopicKind.Noul;
}

public class TopicOption
{
    public int Id { get; set; }
    public int TopicId { get; set; }
    public int SortOrder { get; set; }
    public required string Text { get; set; }
}

// Noul: one row per verse+topic, OptionId null.
// Score and Choice: one row per option per verse. Query and UI pick the Choice winner.
public class VerseTopicAnswer
{
    public int Id { get; set; }
    public int VerseId { get; set; }
    public int TopicId { get; set; }
    public int? OptionId { get; set; }
    public decimal Probability { get; set; }
}
