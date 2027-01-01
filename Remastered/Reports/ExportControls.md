# Pause, Resume and Cancel Exports

Unity project, primary content and Unity package exports started from the web interface can be paused, resumed and cancelled while they run. Pausing keeps the export's progress in the running process, and resuming continues from the step where it stopped. Cancelling stops the export at the next safe point and deletes its incomplete output; the destination folder and everything already in it are left exactly as they were.

To make cancelling safe, an export no longer writes into the destination folder. It writes into a staging folder next to it and replaces the destination only when it is complete.

## Using it in the web interface

The Commands page (Export menu, "Export All Files") works as before: choose a folder, optionally tick "Create Subfolder", then click "Export Unity Project", "Export Primary Content" or "Export Unity Package". If the folder is not empty, the confirmation dialog still asks before the export starts.

While the export runs, a progress panel appears below the export buttons:

- the current step ("Preparing export collections", "Exporting assets", "Post-export: PackageManifestPostExporter", "Moving the export into place") and the number of finished export collections, for example `120 / 4031`;
- a progress bar, striped while the number of steps is not known yet;
- **Pause**, enabled while the export runs. The export finishes the collection it is writing, then stops; the panel shows "Pausing the export after the current step..." until it has stopped and "Paused" afterwards;
- **Resume**, enabled while the export is pausing or paused;
- **Cancel**, enabled while the export runs, is pausing or is paused. The export stops after the current step, its staging folder is deleted and the destination is not changed.

When the export finishes, the page goes to the home page, as the plain form submission did. When it is cancelled or fails, or when it finishes but left something out or changed it, the page stays on the Commands page and the panel shows the outcome, with a list of the first 20 things and the reason for each. If the browser stops waiting for the export request before the export is over, the panel keeps following the export and the page only leaves once it has ended. Opening the Commands page while an export runs, for example in a second tab, shows the panel for that export.

Without scripts the forms submit normally and the export behaves as described below, without the panel.

## HTTP API

The export requests are unchanged and still return only when the export is over, so scripts that wait for them keep working:

| Route | Body (`application/x-www-form-urlencoded`) | Response |
|---|---|---|
| `POST /Export/UnityProject` | `Path`, optional `CreateSubfolder=true` | `302` to `/` once the export finished, failed or was cancelled |
| `POST /Export/PrimaryContent` | `Path`, optional `CreateSubfolder=true` | the same |

While such a request is in progress, these routes answer immediately:

| Route | Effect |
|---|---|
| `GET /Export/Status` | Returns the status of the running export, or the outcome of the most recent one |
| `POST /Export/Pause` | Pauses the running export after its current step |
| `POST /Export/Resume` | Resumes a pausing or paused export |
| `POST /Export/Cancel` | Cancels a running, pausing or paused export after its current step |

All four return the job status as JSON with `Cache-Control: no-store`. A request that does not apply to the current state (pausing when nothing runs, resuming a running export, cancelling a finished one) changes nothing and returns the status, so the requests are idempotent:

```json
{"id":3,"state":"Paused","phase":"Exporting assets","current":120,"total":4031,"failed":0,"destination":"/home/me/Exports/Game","message":null,"skipped_count":0,"skipped":null}
```

| Field | Meaning |
|---|---|
| `id` | Job number, starting at 1 and increasing with every started export; 0 before the first export |
| `state` | `Idle`, `Running`, `Pausing`, `Paused`, `Cancelling`, `Finalizing`, `Succeeded`, `Cancelled` or `Failed` |
| `phase` | The current step |
| `current`, `total` | Finished and total export collections; `total` is 0 while it is not known |
| `failed` | The number of export collections that threw an exception so far. The other collections are exported, so a job can be `Succeeded` with `failed` above 0; its result is then incomplete |
| `destination` | The export folder as requested |
| `message` | The outcome of a finished job, including how many collections could not be exported and where its files are when they could not be moved into place |
| `skipped_count` | The number of things that the export left out or changed so far, which includes the failed collections. See [What is left out](#what-is-left-out) |
| `skipped` | One sentence for each of the first 20 of them, with the file and the reason, or `null` if there are none. The log has all of them |
| `repair` | How a [repair of a project](ProjectRepair.md) ended, for example `Compiles`, and `null` for all other jobs. A repair is a job of its own with the same controls |

`Pausing` means a pause was requested and the export is still writing its current collection; `Paused` means it has stopped. `Finalizing` means the export is complete and its folder is being moved into place; it can no longer be paused or cancelled.

Example:

```sh
curl -X POST --data-urlencode "Path=/home/me/Exports/Game" http://127.0.0.1:PORT/Export/UnityProject &
curl -X POST http://127.0.0.1:PORT/Export/Pause
curl http://127.0.0.1:PORT/Export/Status
curl -X POST http://127.0.0.1:PORT/Export/Resume
```

Only one export runs at a time. Starting a second export while one runs logs an error, leaves the running export alone and returns at once without exporting.

## Design

### ExportControl

`AssetRipper.Export.ExportControl` is a small state machine (`Running`, `Paused`, `Cancelling`, `Completed`) shared between the exporting thread and the threads that handle control requests:

- `Checkpoint()` is called by the export at safe points. It returns immediately while the export runs, blocks on an event (no spinning) while it is paused, and throws `OperationCanceledException` once it is cancelled, including from inside a paused wait.
- `Pause()`, `Resume()` and `Cancel()` return whether they changed the state. A cancel cannot be undone, and after `TryComplete()` every request is ignored, so cancelling a finished export does nothing.
- `TryComplete()` decides the race between the end of the export and a late cancel: it fails if a cancel came first.
- `StepFinished(index, count)` records progress, raises `ProgressReported` and then calls `Checkpoint()`. Its signature matches the exporters' progress events, so it is subscribed to them directly.
- `GetSnapshot()` returns the state, the current phase, the progress and whether the export is actually waiting in a checkpoint.

The safe points are between export collections, after preparation and before every post-exporter. An export collection is written completely before the export pauses or stops, so a staging folder never holds a half-written file from a cancel.

The loops of `ProjectExporter` and `PrimaryContentExporter` do not know the control; it follows them through their events. The fork changed the loops for one thing, collections that throw (see [Collections that throw](#collections-that-throw)). `ExportHandler.Export` gets an overload with an optional `ExportControl`; the existing three-argument method calls it with `null`, and with `null` nothing is subscribed and no checkpoint runs, so exports without a control are identical to before. With a control, `ProjectExportControl` subscribes to `ProjectExporter`'s existing events (`EventExportPreparationStarted`, `EventExportPreparationFinished`, `EventExportStarted`, `EventExportProgressUpdated`) and to `EventExportCollectionFailed`, and adds a checkpoint before each post-exporter. `PrimaryContentExporter` had no progress event, so it gained `EventExportProgressUpdated`, raised after every collection like `ProjectExporter`'s.

### Collections that throw

A collection that throws an exception does not end the export. Both exporters log the exception, count the collection and go on with the next one. `CollectionFailures` keeps the count, and `EventExportCollectionFailed` passes it to `ExportControl.ReportFailures`, from where it reaches the `failed` field of the status. A cancelled export, exhausted memory and a full disk still end the export at once (`ExportFailure`).

After the last collection, one warning sums the failures up, for example "3 of 120 collections could not be exported; see the errors above." What follows depends on the count:

- **Some collections threw.** The export goes on with the post-exporters and finishes. The job is `Succeeded`, and its message says that the result is incomplete and states the count. A Unity package export writes the new package.
- **Every attempted collection threw.** The exporter throws `EveryCollectionFailedException`, so the export ends like any other failed one: no post-exporter runs, and the job is `Failed`. A Unity package export keeps an existing package.

The files that the collection had begun to write are deleted (`IncompleteFile`): the asset file, its `.meta` file and the `.resS` file of an audio clip. An empty or truncated file would be imported as a broken asset, and a Unity package would ship it. A file that another asset wrote to the same path stays, for example a scene with the same path from another bundle, unless the new content had replaced it already. An assembly that cannot be written as a DLL leaves no file either, because it is built in memory first.

A collection whose export only returns `false` is not counted. Its exporter found nothing it could write, for example because a resource file is missing. That is logged as a warning, as it always was, and is not on the list below. If it had created a file, that file is deleted as well.

### What is left out

`SkipReport` collects everything that could not be handled as it is. There is one report for loading and processing a game, which the start page and the Commands page show, and one for each export, which the status and the panel show. Every entry says what it is, in which file, what the problem was and what that means for the result, and is logged as one error. A count follows at the end.

- An asset for which no collection can be created, a component that cannot be written into its scene, a script assembly that cannot be saved or decompiled completely and a post-exporter or StreamingAssets file that fails are each left out alone.
- An asset that two collections contain belongs to one of them, chosen by the position in the files of the game.
- Things that are normal in an intact game are not on the list, for example a sprite that an atlas and its scaled variant share.
- A cancelled export, exhausted memory and a full disk are never treated like this. They end the export (`SkippableFailure`).

### Export job runner

`ExportJobRunner` (in `AssetRipper.GUI.Web.ExportJobs`) runs at most one export at a time. `RunAsync(destination, export)` creates the control and the staging folder, runs `export(control, stagingPath)` on a dedicated thread, then finalizes. Its task completes when the job is over, which is what keeps the export requests synchronous; the request threads stay free for the status and control routes. Any export can be wrapped with one call, which is how both export types are run:

```csharp
await ExportJobRunner.Shared.RunAsync(path, (control, stagingPath) => ExportHandler.Export(gameData, stagingPath, LocalFileSystem.Instance, control));
```

After the export delegate returns, the runner calls one last checkpoint, so a pause or cancel requested during the final step is still honored before the destination changes. The status of the finished job stays available from `GET /Export/Status` until the next export starts.

`RunUnstagedAsync(destination, export)` runs an export with the same single-job rule, status and pause, resume and cancel support, but without a staging folder. It is for exports that already write somewhere temporary and swap the result in at the end. The Unity package export uses it: the package export stages the project next to the package and writes the archive to a temporary file, and it passes the control on to the project export (a checkpoint after every collection) and to the package writer (progress and a checkpoint after every packed entry, shown as the phase "Packing the Unity package"). A cancel deletes the package export's staging folder and temporary file and leaves an existing package unchanged. Once the export has returned, the package is in place, so a cancel that arrives at that moment no longer changes the outcome.

### Staging and replacing the destination

`ExportStaging` creates the staging folder as a sibling of the destination, named `<name>.partial-<8 random hex digits>`, so moving it into place is a rename on the same volume. With "Create Subfolder" the destination is the timestamped subfolder, so the staging folder is created inside the chosen folder. Missing parent folders are created, as the export always did.

- **Success.** If the destination exists, it is renamed to `<name>.old-<random>`, the staging folder is renamed to the destination, and the old folder is deleted. If the second rename fails, the old folder is renamed back, so the destination never ends up missing. Renames are retried a few times because virus scanners and indexers briefly lock new files. If the destination cannot be replaced, the job fails and its message names the staging folder that holds the complete export.
- **Cancel.** The staging folder is deleted. The destination is never touched. Parent folders that were created for the export are removed again if they are still empty (a non-recursive delete, so a folder with content is never removed).
- **Failure.** A collection that throws does not fail the export (see [Collections that throw](#collections-that-throw)). A post-exporter that throws is left out (see [What is left out](#what-is-left-out)). The export fails when the memory or the disk is full, when every collection threw, or when something else outside the collections throws. The partial output is then moved into place exactly like a finished export, and the job reports `Failed` with the exception message. This keeps the end state of a failed export the same as before staging existed: the old code deleted the destination (after consent) and exported into it, so a failed export left its partial output at the destination. If the move fails, the partial output stays in the staging folder and the message says where. The exception is logged as an error.

The consent prompt is unchanged and still comes before the export starts; declining it still aborts without changing anything. The difference is that the old destination is now deleted only after the new export is complete. Consent covers the content the destination had when the export started: if the destination was empty or missing then but has content when the export finishes, it is not replaced, and the job fails with the export left in its staging folder.

Only the destination, the staging folder, the temporary `.old-` folder and parent folders created for the export are ever changed. A destination without a parent folder (a drive or file system root) is refused before anything is written; the old code would have tried to delete its contents after consent.

## Limitations

- An export can only stop between collections. A collection that takes a long time, such as the one that decompiles all scripts, finishes before a pause or cancel takes effect; the panel shows "Pausing" or "Cancelling" meanwhile. The preparation step that builds the collection list has no checkpoint inside it either.
- While an export replaces an existing destination, the old and the new export exist side by side until the end, so the free space needed is up to twice the export size. The old code deleted the destination first.
- The export's own log lines ("Attempting to export assets to ...") and the paths in its settings name the staging folder; the runner logs which destination it replaces.
- Phase and outcome texts in the status come from the export and are English; the panel's labels and buttons are localized.
- Loading another game or resetting while an export runs is not blocked; the running export keeps its own reference to the game it started with.
- Exports started without the web interface (the command line tools and other hosts that call `ExportHandler.Export` directly) have no control attached and work as before, without staging.
- The staging folder is created in the destination's parent folder, so that folder must be writable. Exporting into an existing, empty folder whose parent is read-only now fails before anything is written; the old code exported into it directly.
- If the program exits while an export runs, its `<name>.partial-<random>` folder stays next to the destination and has to be deleted by hand. The destination itself is unchanged.

## Tests

- `AssetRipper.Export.Tests/ExportControls/ExportControlTests`: pause blocks a checkpoint until resume, resume continues through later checkpoints, cancel unblocks a paused checkpoint and throws, idempotent pause, resume and cancel, cancel after completion is a no-op, a cancel before completion wins, progress is reported before the checkpoint that follows it.
- `AssetRipper.Export.Tests/ExportControls/ControlledExportTests`: a real `ExportHandler` export of a small in-memory game that pauses after the first collection (exactly one asset written, no post-export output while paused, all assets after resume), cancels after the first collection, cancels while paused, cancels before post-export, and an untouched control produces the same files as no control. The primary content exporter reports every collection and stops at the control's checkpoint.
- `AssetRipper.GUI.Web.Tests/ExportJobs/ExportStagingTests`: staging folder placement (also with a trailing separator), commit with and without an existing destination, a commit that cannot move the export into place restores the previous destination and keeps the staging folder (Windows only, where an open file blocks the rename), discard keeps the destination byte-identical, created parent folders are removed only while empty, content added during the export is not replaced, file and root destinations are refused.
- `AssetRipper.GUI.Web.Tests/ExportJobs/ExportJobRunnerTests`: status transitions through `Running`, `Pausing`, `Paused` and `Succeeded`, a second export is rejected while one runs, cancel keeps an existing destination byte-identical and removes the staging folder, cancel while paused, cancel during the last step, the failure behavior described above, a root destination, and concurrent status reads and control requests from several threads.
- `AssetRipper.GUI.Web.Tests/ExportJobs/ExportJobIntegrationTests`: the runner around real Unity project and primary content exports on disk: a finished export replaces the destination, a cancel after the first collection leaves the destination unchanged, and a paused primary content export resumes and finishes.
- `AssetRipper.Export.Tests/ExportFailures/CollectionFailuresTests`: both exporters count the collections that throw and not the ones that return `false`, fail only after the last collection when every one threw, and log one closing warning.
- `AssetRipper.Export.Tests/ExportFailures/LeftoverFileTests` and `IncompleteFileTests`: an animation clip, a prefab and a scene that throw leave no file in the project and no entry in a Unity package, also when only the `.meta` file cannot be made; the file of another asset at the same path is kept.
- `AssetRipper.GUI.Web.Tests/ExportJobs/IncompleteExportTests`: a partly and a completely failed Unity project, primary content and Unity package export through the runner (state, count, message, files, the existing package), the count while the export runs, a cancel after failures, and the panel and script of the Commands page.
- `AssetRipper.GUI.Web.Tests/ExportJobs/ExportJobEndpointsTests`: the JSON field names and the state as a string, the no-cache header, control requests without a running export, and the progress panel's markup (hidden without scripts, localized buttons that do not submit forms).

## Validation with a real game

Content Warning (Unity 6000.0, Mono) was loaded over the HTTP API and exported with the Debug build while the status route was polled:


| Scenario | Result |
|---|---|
| Unity project export (8658 steps), paused at step 136 | The status stayed `Paused` at 136 for 6 seconds, the staging folder did not change, and the destination did not exist yet. After Resume the export finished (`Succeeded`, 11979 files) and no staging folder was left. |
| Unity project export into a folder that already held files, cancelled mid-way | `Cancelled`. The existing files were byte-identical, nothing was added, and no staging folder was left. |
| Unity package export, paused and resumed | Progress stayed frozen while paused; the export finished and wrote the package. |
| Unity package export next to an existing package, cancelled while packing | `Cancelled`. The old package was byte-identical and no staging folder or temporary file was left. A following export without cancelling replaced it. |
| Commands page in a browser | The panel appeared with the phase and count, Pause stopped the export ("Paused. The export continues from here when it is resumed."), Cancel ended it ("The export was cancelled. Existing files were not changed."), and the destination folder was never created. |

The progress bar is drawn without a width animation: with the status polled twice a second, a running animation, or one paused in a background page, showed an old value.
