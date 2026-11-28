# Clear runs

This file defines the step `clear-runs`.
Read `Design.MD` for the config and the error rule.
The program does not read this file to decide what to delete.

Set `VerseLabeling.Step` to `clear-runs`.
The program deletes the labeling rows.
The program deletes `current-run.json`.
The program deletes the run logs.
The program keeps the extracted Bible and its metadata.
The program does not call the API.
The program does not read the API key.
The program does not read `Books`, `Chapters`, `Summary`, `ImmediateContext`, `Topics`, `Rpm`, `RetryDelaySeconds`, `ForceNewRun`, `InputTokenCost`, `OutputTokenCost`, or `ReasoningEffort` for this step.
The program does not write `current-run.json`.

The program deletes these tables when they exist, in this order:

- `VerseTopicAnswers`
- `LabelRunTopicAnswers`
- `LabelRunTopics`
- `VerseTagResolutions`
- `LabelRunTags`
- `VerseTagMappings`
- `VerseTagParents`
- `VerseTags`
- `LabelRunChapters`
- `LabelRuns`
- `ChapterContexts`

`LabelRunTopicAnswers`, `LabelRunTopics`, `VerseTagResolutions`, `LabelRunTags`, `LabelRunChapters`, and `LabelRuns` are not part of the model.
The program deletes each of those tables when it still exists.
One transaction holds those deletes.
The program keeps `BibleBook`, `BibleVerse`, `BookLabel`, `BookLabelMapping`, `BookOrder`, `BookOrderItem`, and `Topic`.

The program deletes `current-run.json` when that file exists.
The program deletes the folder `out/verse-labeling`.
That folder holds the run logs.
The program writes how many verse tags it cleared.
The program writes whether it cleared the current run.
The program writes that it cleared the run logs.

Set `Step` back to `label-is-israelites` before the next labeling run.
