if (args.Length > 0)
{
    Console.WriteLine("A process argument is not allowed.");
    Environment.ExitCode = 1;
    return;
}

await RunAsync();

static async Task RunAsync()
{
    try
    {
        string? apiKey = null;
        var usageCapture = new UsageCapture();
        await using var provider = (ServiceProvider)await CommonUtils.CreateServiceProviderAsync(services =>
            services.AddSingleton<IChatClient>(sp =>
                ChatClientFactory.Create(sp.GetRequiredService<ConfigProvider>(), apiKey!, usageCapture)));

        var config = provider.GetRequiredService<ConfigProvider>();
        var step = config.AppConfig.VerseLabeling?.Step?.Trim();
        if (step == ClearRuns.StepName)
        {
            await using var clearScope = provider.CreateAsyncScope();
            var clearDatabase = clearScope.ServiceProvider.GetRequiredService<LabelingContext>();
            await ClearRuns.RunAsync(clearDatabase, config);
            return;
        }

        if (step == TopicLabeler.StepName)
        {
            var topicSettings = TopicSettings.Read(config.AppConfig, config.AppConfigPath);
            var jevKey = ApiKeyReader.ReadJev();
            await using var topicScope = provider.CreateAsyncScope();
            var topicDatabase = topicScope.ServiceProvider.GetRequiredService<LabelingContext>();
            var topics = new TopicLabeler(topicDatabase, config, jevKey);
            await topics.RunAsync(topicSettings);
            return;
        }

        var settings = RunSettings.Read(config.AppConfig, config.AppConfigPath);
        apiKey = ApiKeyReader.Read();

        await using var scope = provider.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LabelingContext>();
        var chat = scope.ServiceProvider.GetRequiredService<IChatClient>();
        var labeler = new IsraeliteLabeler(database, config, chat, apiKey, usageCapture);
        await labeler.RunAsync(settings);
    }
    catch (LabelingException ex)
    {
        Console.WriteLine(ex.Message);
        Environment.ExitCode = 1;
    }
}
