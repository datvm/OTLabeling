using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;

namespace VerseLabeling.Services;

sealed class TopicLabeler(LabelingContext database, ConfigProvider config, string apiKey)
{
    public const string StepName = "label-topics";

    public async Task RunAsync(TopicSettings settings)
    {
        CurrentRun? run = null;
        SelectedChapter? current = null;
        try
        {
            List<SelectedChapter> chapters;
            List<RunTopic> topics;
            var stored = settings.ForceNewRun ? null : CurrentRun.Read(config.AppConfigPath);
            if (stored is null)
            {
                chapters = (await SelectChaptersAsync(settings)).ToList();
                run = await InsertRunAsync(settings, chapters);
                topics = run.TopicList();
                Console.WriteLine($"Run {run.RunKey} started.");
            }
            else
            {
                if (!stored.Step.Equals(settings.Step, StringComparison.Ordinal))
                    throw new LabelingException($"Run {stored.RunKey} is step '{stored.Step}'.");

                run = stored;
                run.Status = CurrentRun.StatusRunning;
                run.Rpm = settings.Rpm;
                run.BaseUrl = JevClient.BaseUrl;
                run.Model = settings.Model;
                run.Save(config.AppConfigPath);
                topics = run.TopicList();
                chapters = await run.MissingChaptersAsync(database);
                if (chapters.Count == 0)
                {
                    run.Status = CurrentRun.StatusCompleted;
                    run.Save(config.AppConfigPath);
                    Console.WriteLine($"Run {run.RunKey} has no missing chapters.");
                    return;
                }

                Console.WriteLine($"Run {run.RunKey} resumed. {chapters.Count} chapters remain.");
            }

            var topicIds = await TopicIdsAsync(topics);
            Console.WriteLine("Topics: " + string.Join(", ", topics.Select(topic => topic.Code)) + ".");
            var log = new RunLog(Path.Combine(
                config.AppConfigPath,
                "out",
                "verse-labeling",
                run.Step,
                run.RunKey));
            log.WriteSettings(
                run,
                settings.RetryDelaySeconds,
                string.Join(',', topics.Select(topic => topic.Code)),
                settings.Parallelism);
            log.WriteTopics(topics);

            using var jev = new JevClient(apiKey);
            gap = TimeSpan.FromSeconds(60d / settings.Rpm);
            workerFailure = null;

            async Task LabelChapterAsync(SelectedChapter chapter)
            {
                Console.WriteLine($"{chapter.Book.Code} {chapter.Chapter} started.");
                var seen = new HashSet<int>();
                foreach (var verse in chapter.Verses)
                {
                    if (!seen.Add(verse.VerseNumber))
                        throw new LabelingException($"Verse {verse.VerseNumber} is repeated in {chapter.Book.Code} {chapter.Chapter}.");
                }

                var (summary, immediate) = await ContextForAsync(chapter);
                var request = TopicPrompt.Build(summary, immediate, chapter.Verses, topics);
                await WaitForTurnAsync();
                var body = await SendAsync(jev, settings.Model, request, settings.RetryDelaySeconds);
                ReportUsage(TopicCheck.ReadUsage(body));
                lock (logLock)
                    log.WriteRaw(chapter.Book.Code, chapter.Chapter, Redact(body));
                var response = TopicCheck.Parse(body);
                var result = TopicCheck.Check(response, chapter.Verses, topics);
                if (result.Errors.Count > 0)
                    throw new LabelingException("The check failed: " + string.Join(' ', result.Errors));

                await SaveChapterAsync(run, chapter, topics, result.Verdicts, topicIds);
                lock (logLock)
                    log.AppendTopics(chapter.Book.Code, chapter.Chapter, result.Verdicts);
                Console.WriteLine($"{chapter.Book.Code} {chapter.Chapter} done.");
            }

            var workers = new Task[settings.Parallelism];
            var remaining = new ConcurrentQueue<SelectedChapter>(chapters);
            for (var index = 0; index < workers.Length; index++)
            {
                workers[index] = Task.Run(async () =>
                {
                    while (Volatile.Read(ref workerFailure) is null && remaining.TryDequeue(out var chapter))
                    {
                        try
                        {
                            await LabelChapterAsync(chapter);
                        }
                        catch (Exception ex)
                        {
                            if (Interlocked.CompareExchange(ref workerFailure, ex, null) is null)
                                Console.WriteLine($"{chapter.Book.Code} {chapter.Chapter} failed.");
                        }
                    }
                });
            }

            await Task.WhenAll(workers);
            if (workerFailure is not null)
            {
                current = null;
                ExceptionDispatchInfo.Capture(workerFailure).Throw();
            }

            current = null;
            run.Status = CurrentRun.StatusCompleted;
            await PersistAsync(() =>
            {
                run.Save(config.AppConfigPath);
                return Task.CompletedTask;
            });
            Console.WriteLine("Run completed.");
        }
        catch (Exception ex)
        {
            if (current is not null)
                Console.WriteLine($"{current.Book.Code} {current.Chapter} failed.");

            await MarkFailedAsync(run);
            if (ex is LabelingException)
                throw;

            throw new LabelingException(Redact(FullMessage(ex)));
        }
    }

    const int MaxContinuousRetries = int.MaxValue;
    static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMilliseconds(int.MaxValue);

    readonly SemaphoreSlim persistLock = new(1, 1);
    readonly object rateLock = new();
    readonly object usageLock = new();
    readonly object logLock = new();
    TimeSpan gap;
    DateTime backoffUntilUtc;
    long? requestStart;
    Exception? workerFailure;
    int retryStreak;
    long totalInputTokens;
    long totalOutputTokens;

    async Task WaitForTurnAsync()
    {
        while (true)
        {
            TimeSpan wait;
            lock (rateLock)
            {
                wait = TimeSpan.Zero;
                var now = DateTime.UtcNow;
                if (now < backoffUntilUtc)
                    wait = backoffUntilUtc - now;

                if (wait <= TimeSpan.Zero && requestStart is long started)
                {
                    var remain = gap - Stopwatch.GetElapsedTime(started);
                    if (remain > TimeSpan.Zero)
                        wait = remain;
                }

                if (wait <= TimeSpan.Zero)
                {
                    requestStart = Stopwatch.GetTimestamp();
                    return;
                }
            }

            await Task.Delay(wait);
        }
    }

    async Task<string> SendAsync(JevClient jev, string model, TopicRequest request, int retryDelaySeconds)
    {
        var longContext = false;
        while (true)
        {
            try
            {
                var body = await jev.AskAsync(model, request, longContext);
                lock (rateLock)
                    retryStreak = 0;
                return body;
            }
            catch (JevContextException) when (!longContext)
            {
                longContext = true;
                Console.WriteLine("The request exceeds the context length. The next attempt uses long context.");
            }
            catch (JevRetryException ex)
            {
                TimeSpan wait;
                int streak;
                lock (rateLock)
                {
                    if (retryStreak == MaxContinuousRetries)
                    {
                        Console.WriteLine($"The API returned {ex.Status}. The retry limit of {MaxContinuousRetries} was reached.");
                        throw new LabelingException("The API call failed: HTTP " + ex.Status.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    }

                    retryStreak++;
                    streak = retryStreak;
                    wait = RetryDelay(retryDelaySeconds, streak);
                    backoffUntilUtc = DateTime.UtcNow + wait;
                }

                var waitSeconds = (long)wait.TotalSeconds;
                Console.WriteLine($"The API returned {ex.Status}. Retry {streak}. The next attempt waits {waitSeconds} seconds.");
                await Task.Delay(wait);
                await WaitForTurnAsync();
            }
        }
    }

    void ReportUsage((long? Input, long? Output) usage)
    {
        if (usage.Input is not long input || usage.Output is not long output)
        {
            Console.WriteLine("Tokens are not available.");
            return;
        }

        long totalIn;
        long totalOut;
        lock (usageLock)
        {
            totalInputTokens += input;
            totalOutputTokens += output;
            totalIn = totalInputTokens;
            totalOut = totalOutputTokens;
        }

        Console.WriteLine(
            $"Tokens in {input} out {output}. Cost is not available. Total in {totalIn} out {totalOut}. Cost is not available.");
    }

    static TimeSpan RetryDelay(int baseSeconds, int streak)
    {
        var doublings = (streak - 1) / 3;
        long seconds = baseSeconds;
        for (var i = 0; i < doublings && seconds <= long.MaxValue / 2; i++)
            seconds *= 2;

        var delay = TimeSpan.FromSeconds(seconds);
        return delay <= MaxRetryDelay ? delay : MaxRetryDelay;
    }

    async Task<IReadOnlyList<SelectedChapter>> SelectChaptersAsync(TopicSettings settings)
    {
        var storedBooks = await database.BibleBooks.ToListAsync();
        var byCode = storedBooks.ToDictionary(book => book.Code, StringComparer.OrdinalIgnoreCase);
        var books = new List<BibleBook>(settings.BookCodes.Count);
        foreach (var code in settings.BookCodes)
        {
            if (!byCode.TryGetValue(code, out var book))
                throw new LabelingException($"Book code '{code}' is not a book code.");

            books.Add(book);
        }

        var selected = new List<SelectedChapter>();
        foreach (var book in books)
        {
            var stored = await database.BibleVerses
                .Where(verse => verse.BookId == book.Id)
                .Select(verse => verse.Chapter)
                .Distinct()
                .ToListAsync();
            if (stored.Count == 0)
                throw new LabelingException($"{book.Code} has no verses.");

            var numbers = ChapterNumbers(book.Code, stored, settings.Range);
            var verses = await database.BibleVerses
                .Where(verse => verse.BookId == book.Id && numbers.Contains(verse.Chapter))
                .OrderBy(verse => verse.Chapter)
                .ThenBy(verse => verse.VerseNumber)
                .ToListAsync();
            var byChapter = verses
                .GroupBy(verse => verse.Chapter)
                .ToDictionary(group => group.Key, group => (IReadOnlyList<BibleVerse>)group.ToList());

            foreach (var number in numbers)
                selected.Add(new SelectedChapter(book, number, byChapter[number], selected.Count + 1, selected.Count == 0));
        }

        return selected;
    }

    static List<int> ChapterNumbers(string bookCode, List<int> stored, ChapterRange? range)
    {
        if (range is null)
            return stored.Order().ToList();

        var present = stored.ToHashSet();
        var last = stored.Max();
        var end = range.End ?? last;
        if (range.Start > end)
            throw new LabelingException($"Chapter {range.Start} is not in {bookCode}.");

        var numbers = new List<int>();
        for (var number = range.Start; number <= end; number++)
        {
            if (!present.Contains(number))
                throw new LabelingException($"Chapter {number} is not in {bookCode}.");

            numbers.Add(number);
        }

        return numbers;
    }

    async Task<CurrentRun> InsertRunAsync(TopicSettings settings, IReadOnlyList<SelectedChapter> chapters)
    {
        IReadOnlyList<TopicSpec> resolved;
        await using var transaction = await database.Database.BeginTransactionAsync();
        try
        {
            resolved = await ResolveTopicsAsync(settings.Topics);
            await database.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (Exception ex)
        {
            DetachExceptRun();
            if (ex is LabelingException)
                throw;

            var detail = ex is DbUpdateException update
                ? update.InnerException?.Message ?? update.Message
                : ex.Message;
            if (detail.Contains("Topics.Code", StringComparison.OrdinalIgnoreCase))
                throw new LabelingException("A topic code already exists.");

            throw new LabelingException("The database write failed: " + detail);
        }

        DetachExceptRun();
        var topics = resolved
            .Select(topic => new RunTopic(
                topic.Code,
                topic.Title,
                topic.Question,
                topic.Note ?? "",
                topic.SortOrder,
                topic.Kind ?? TopicKind.Noul,
                topic.Categories,
                topic.Levels))
            .ToList();
        var run = CurrentRun.Begin(
            settings.Step,
            settings.ChaptersText,
            settings.Summary,
            settings.ImmediateContext,
            settings.Rpm,
            JevClient.BaseUrl,
            settings.Model,
            chapters,
            topics);
        run.Save(config.AppConfigPath);
        return run;
    }

    async Task<IReadOnlyList<TopicSpec>> ResolveTopicsAsync(IReadOnlyList<TopicSpec> topics)
    {
        var codes = topics.Select(topic => topic.Code).ToArray();
        var rows = await database.Topics
            .Where(row => codes.Contains(row.Code))
            .ToListAsync();
        var byCode = new Dictionary<string, Topic>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
            byCode[row.Code] = row;

        foreach (var topic in topics)
        {
            if (!byCode.TryGetValue(topic.Code, out var row))
            {
                var title = RequiredText(topic.Title, topic.Code, "title");
                var question = RequiredText(topic.Question, topic.Code, "question");
                row = new Topic
                {
                    Code = topic.Code,
                    Title = title,
                    Question = question,
                    Note = topic.Note ?? "",
                    Kind = topic.Kind ?? TopicKind.Noul,
                };
                database.Topics.Add(row);
                byCode[row.Code] = row;
            }
            else
            {
                database.Topics.Attach(row);
                if (HasWords(topic.Title))
                    row.Title = topic.Title;
                if (HasWords(topic.Question))
                    row.Question = topic.Question;
                if (topic.Note is not null)
                    row.Note = topic.Note;

                row.Title = RequiredText(row.Title, topic.Code, "title");
                row.Question = RequiredText(row.Question, topic.Code, "question");
                if (topic.Kind is TopicKind kind && row.Kind != kind)
                {
                    if (await TopicHasAnswersAsync(row.Id))
                        throw new LabelingException($"Topic '{topic.Code}' has answers, so its kind stays {row.Kind}.");

                    row.Kind = kind;
                }
            }
        }

        await database.SaveChangesAsync();

        var resolved = new List<TopicSpec>(topics.Count);
        foreach (var topic in topics)
        {
            var row = byCode[topic.Code];
            var options = await SyncOptionsAsync(row, topic);
            var categories = row.Kind == TopicKind.Choice ? options : Array.Empty<string>();
            var levels = row.Kind == TopicKind.Score ? options : Array.Empty<string>();
            resolved.Add(new TopicSpec(
                row.Code,
                row.Title,
                row.Question,
                row.Note,
                topic.SortOrder,
                row.Kind,
                categories,
                levels));
        }

        return resolved;
    }

    async Task<IReadOnlyList<string>> SyncOptionsAsync(Topic row, TopicSpec topic)
    {
        if (row.Kind == TopicKind.Noul)
        {
            await RemoveOptionsAsync(row);
            return [];
        }

        if (topic.Kind is null)
            return await StoredOptionsAsync(row);

        var wanted = row.Kind == TopicKind.Score ? topic.Levels : topic.Categories;
        if (wanted.Count < TopicLimits.MinimumOptions)
            throw new LabelingException($"Topic '{row.Code}' needs at least two options.");

        if (row.Kind == TopicKind.Score && wanted.Count > TopicLimits.MaximumScoreLevels)
            throw new LabelingException($"Topic '{row.Code}' has more than ten score levels.");

        var existing = await database.TopicOptions
            .Where(option => option.TopicId == row.Id)
            .OrderBy(option => option.SortOrder)
            .ToListAsync();
        foreach (var option in existing)
            database.TopicOptions.Attach(option);

        var byText = new Dictionary<string, TopicOption>(StringComparer.OrdinalIgnoreCase);
        foreach (var option in existing)
            byText[option.Text] = option;

        var keep = new List<TopicOption>();
        foreach (var text in wanted)
        {
            if (byText.TryGetValue(text, out var option))
                keep.Add(option);
        }

        var keepIds = keep.Select(option => option.Id).ToHashSet();
        foreach (var option in existing)
        {
            if (keepIds.Contains(option.Id))
                continue;

            var used = await database.VerseTopicAnswers.AnyAsync(answer => answer.OptionId == option.Id);
            if (used)
                throw new LabelingException($"Topic '{row.Code}' option '{option.Text}' has answers.");

            database.TopicOptions.Remove(option);
        }

        for (var index = 0; index < keep.Count; index++)
            keep[index].SortOrder = -(index + 1);

        if (existing.Count > 0)
            await database.SaveChangesAsync();

        for (var index = 0; index < wanted.Count; index++)
        {
            var text = wanted[index];
            if (byText.TryGetValue(text, out var option) && keepIds.Contains(option.Id))
            {
                option.Text = text;
                option.SortOrder = index;
                continue;
            }

            database.TopicOptions.Add(new TopicOption
            {
                TopicId = row.Id,
                Text = text,
                SortOrder = index,
            });
        }

        return wanted;
    }

    async Task RemoveOptionsAsync(Topic row)
    {
        var existing = await database.TopicOptions
            .Where(option => option.TopicId == row.Id)
            .ToListAsync();
        foreach (var option in existing)
        {
            var used = await database.VerseTopicAnswers.AnyAsync(answer => answer.OptionId == option.Id);
            if (used)
                throw new LabelingException($"Topic '{row.Code}' option '{option.Text}' has answers.");

            database.TopicOptions.Attach(option);
            database.TopicOptions.Remove(option);
        }
    }

    async Task<bool> TopicHasAnswersAsync(int topicId) =>
        await database.VerseTopicAnswers.AnyAsync(answer => answer.TopicId == topicId);

    async Task<IReadOnlyList<string>> StoredOptionsAsync(Topic row)
    {
        var texts = await database.TopicOptions
            .Where(option => option.TopicId == row.Id)
            .OrderBy(option => option.SortOrder)
            .ThenBy(option => option.Id)
            .Select(option => option.Text)
            .ToListAsync();
        if (texts.Count < TopicLimits.MinimumOptions)
            throw new LabelingException($"Topic '{row.Code}' needs at least two options.");

        if (row.Kind == TopicKind.Score && texts.Count > TopicLimits.MaximumScoreLevels)
            throw new LabelingException($"Topic '{row.Code}' has more than ten score levels.");

        return texts;
    }

    static string RequiredText(string text, string code, string field)
    {
        if (!HasWords(text))
            throw new LabelingException($"Topic '{code}' has a blank {field}.");

        return text.Trim();
    }

    async Task<Dictionary<string, int>> TopicIdsAsync(IReadOnlyList<RunTopic> topics)
    {
        var codes = topics.Select(topic => topic.Code).ToArray();
        var rows = await database.Topics
            .Where(row => codes.Contains(row.Code))
            .Select(row => new { row.Id, row.Code })
            .ToListAsync();
        var byCode = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
            byCode[row.Code] = row.Id;

        foreach (var topic in topics)
        {
            if (!byCode.ContainsKey(topic.Code))
                throw new LabelingException($"Topic '{topic.Code}' is not stored.");
        }

        return byCode;
    }

    async Task SaveChapterAsync(
        CurrentRun run,
        SelectedChapter chapter,
        IReadOnlyList<RunTopic> topics,
        IReadOnlyList<TopicVerdict> verdicts,
        IReadOnlyDictionary<string, int> topicIds)
    {
        await PersistAsync(async () =>
        {
            await using var transaction = await database.Database.BeginTransactionAsync();
            try
            {
                var byVerse = verdicts.ToLookup(verdict => verdict.VerseNumber);
                foreach (var verse in chapter.Verses)
                {
                    var rows = byVerse[verse.VerseNumber].ToList();
                    if (rows.Count != topics.Count)
                        throw new LabelingException($"Verse {verse.VerseNumber} topic count is {rows.Count}.");

                }

                var verseIds = chapter.Verses.Select(verse => verse.Id).ToArray();
                var ids = topics.Select(topic => topicIds[topic.Code]).ToArray();
                await database.VerseTopicAnswers
                    .Where(row => verseIds.Contains(row.VerseId) && ids.Contains(row.TopicId))
                    .ExecuteDeleteAsync();

                var optionRows = await database.TopicOptions
                    .Where(option => ids.Contains(option.TopicId))
                    .ToListAsync();
                var optionsByTopic = new Dictionary<int, Dictionary<int, int>>();
                foreach (var option in optionRows)
                {
                    if (!optionsByTopic.TryGetValue(option.TopicId, out var byOrder))
                    {
                        byOrder = [];
                        optionsByTopic[option.TopicId] = byOrder;
                    }

                    byOrder[option.SortOrder] = option.Id;
                }

                foreach (var verse in chapter.Verses)
                {
                    foreach (var verdict in byVerse[verse.VerseNumber])
                    {
                        var topicId = topicIds[verdict.Topic.Code];
                        if (verdict.Topic.Kind == TopicKind.Noul)
                        {
                            if (verdict.Probability is not decimal probability)
                                throw new LabelingException($"Topic '{verdict.Topic.Code}' has no probability.");

                            database.VerseTopicAnswers.Add(new VerseTopicAnswer
                            {
                                VerseId = verse.Id,
                                TopicId = topicId,
                                Probability = probability,
                            });
                            continue;
                        }

                        if (verdict.Probabilities.Count == 0)
                            throw new LabelingException($"Topic '{verdict.Topic.Code}' has no probabilities.");

                        if (!optionsByTopic.TryGetValue(topicId, out var byOrder))
                            throw new LabelingException($"Topic '{verdict.Topic.Code}' has no options.");

                        foreach (var item in verdict.Probabilities)
                        {
                            if (!byOrder.TryGetValue(item.SortOrder, out var optionId))
                                throw new LabelingException($"Topic '{verdict.Topic.Code}' has no option {item.SortOrder}.");

                            database.VerseTopicAnswers.Add(new VerseTopicAnswer
                            {
                                VerseId = verse.Id,
                                TopicId = topicId,
                                OptionId = optionId,
                                Probability = item.Probability,
                            });
                        }
                    }
                }

                await database.SaveChangesAsync();
                await transaction.CommitAsync();
                DetachExceptRun();
                run.MarkFilled(chapter.Book.Code, chapter.Chapter);
                run.Save(config.AppConfigPath);
            }
            catch
            {
                DetachExceptRun();
                throw;
            }
        });
    }

    async Task<(string? Summary, string? Immediate)> ContextForAsync(SelectedChapter chapter)
    {
        if (chapter.Chapter <= 1)
            return (null, null);

        return await PersistAsync(async () =>
        {
            var stored = await database.ChapterContexts
                .Where(row => row.BookId == chapter.Book.Id && row.Chapter == chapter.Chapter - 1)
                .FirstOrDefaultAsync();
            if (stored is null || !HasWords(stored.SummarySoFar) || !HasWords(stored.ImmediateContext))
                return ((string?)null, (string?)null);

            return (stored.SummarySoFar, stored.ImmediateContext);
        });
    }

    static bool HasWords(string? text) =>
        text?.Any(char.IsLetterOrDigit) == true;

    async Task MarkFailedAsync(CurrentRun? run)
    {
        if (run is null || string.IsNullOrWhiteSpace(run.RunKey))
            return;

        try
        {
            await PersistAsync(() =>
            {
                run.Status = CurrentRun.StatusFailed;
                run.Save(config.AppConfigPath);
                return Task.CompletedTask;
            });
        }
        catch
        {
            // The original error still exits the process.
        }
    }

    async Task PersistAsync(Func<Task> work)
    {
        await persistLock.WaitAsync();
        try
        {
            await work();
        }
        finally
        {
            persistLock.Release();
        }
    }

    async Task<T> PersistAsync<T>(Func<Task<T>> work)
    {
        await persistLock.WaitAsync();
        try
        {
            return await work();
        }
        finally
        {
            persistLock.Release();
        }
    }

    void DetachExceptRun()
    {
        foreach (var entry in database.ChangeTracker.Entries().ToList())
            entry.State = EntityState.Detached;
    }

    string Redact(string message) =>
        message.Replace(apiKey, "[api key]", StringComparison.Ordinal);

    static string FullMessage(Exception exception)
    {
        var parts = new List<string>();
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (parts.Contains(current.Message))
                continue;

            parts.Add(current.Message);
        }

        return string.Join(' ', parts);
    }
}
