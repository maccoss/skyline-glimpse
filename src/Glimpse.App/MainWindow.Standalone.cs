using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Glimpse.Core.Assignment;
using Glimpse.Core.Document;
using Glimpse.Core.Library;
using Glimpse.Library;
using Glimpse.Skyline;
using Microsoft.Win32;

namespace Glimpse.App;

/// <summary>
/// Glimpse without Skyline's Tools menu: started from the Start Menu (or by double-clicking the exe), it
/// browses a data file on its own, or reads a Skyline document from its .sky file with the installed
/// Skyline run in the background.
/// </summary>
public partial class MainWindow
{
    private const string NeedsDocument =
        "Needs a Skyline document: Open document... reads a .sky file, or start Glimpse from Skyline's Tools menu.";

    private const string NeedsSkyline =
        "Glimpse was not started from Skyline's Tools menu, so there is no Skyline window to follow.";

    /// <summary>Cancels the .sky file being read.</summary>
    private CancellationTokenSource? _skyCts;

    /// <summary>Each control's own tooltip, put back when the control is enabled again.</summary>
    private readonly Dictionary<Control, object?> _enabledToolTips = new();

    private readonly StandaloneShortcut _shortcut = StandaloneShortcut.ForThisBuild();

    /// <summary>
    /// At startup: re-point an existing Start Menu shortcut at this build (Skyline moves its tools on every
    /// update), and show what is available without a document.
    /// </summary>
    private void InitStandalone()
    {
        _shortcut.Refresh(App.WriteLog);
        UpdateShortcutButton();
        UpdateDocumentControls();
        if (_skyline is null)
        {
            SkylineText.Text = "Standalone";
            DocumentText.Text = "No Skyline document. Open a data file to browse it on its own (its peptide-like "
                + "isotope envelopes are labeled), or Open document... to read a .sky file with Skyline.";
        }
    }

    /// <summary>
    /// Enable what needs a Skyline document (XICs, assigned signal, document labels) only when there is one,
    /// and Follow Skyline only when Skyline started Glimpse. A disabled control says why in its tooltip.
    /// </summary>
    private void UpdateDocumentControls()
    {
        var hasDocument = _document.Precursors.Count > 0;
        foreach (var control in new Control[]
                 {
                     AssignedCheck, XicModeCombo, XicLevelCombo, XicSeparateCheck, IntegratedOnlyCheck,
                     LabelSourceCombo, IonTypesMenu, ChargesMenu, ShowMzCheck, DuplicatesCheck,
                 })
        {
            SetAvailable(control, hasDocument, NeedsDocument);
        }
        SetAvailable(FollowSkylineCheck, _skyline is not null, NeedsSkyline);
    }

    private void SetAvailable(Control control, bool available, string reason)
    {
        if (!_enabledToolTips.ContainsKey(control))
            _enabledToolTips[control] = control.ToolTip;
        control.IsEnabled = available;
        control.ToolTip = available ? _enabledToolTips[control] : reason;
        ToolTipService.SetShowOnDisabled(control, true);
    }

    private void UpdateShortcutButton()
    {
        var exists = _shortcut.Exists;
        ShortcutButton.Content = exists ? "In Start Menu" : "Add to Start Menu";
        ShortcutButton.ToolTip = exists
            ? $"Start Menu > MacCoss Lab, UW > Skyline Glimpse opens Glimpse without Skyline. Click to create it again.\n{_shortcut.ShortcutPath}"
            : "Add Skyline Glimpse to the Start Menu, to open data files or .sky documents without starting Skyline first";
    }

    private void OnCreateShortcut(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = _shortcut.Create();
            App.WriteLog("Start Menu shortcut created: " + path);
            MessageBox.Show(this,
                $"Added Skyline Glimpse to the Start Menu (MacCoss Lab, UW):\n{path}\n\n"
                + "It opens Glimpse without Skyline: open a data file, or a .sky document with Open document....\n\n"
                + "Skyline keeps its tools inside its own program folder, which moves when Skyline updates. Glimpse "
                + "points the shortcut at the new folder the next time you start it from Skyline's Tools menu.",
                "Skyline Glimpse", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            App.WriteLog("Could not create the Start Menu shortcut: " + ex);
            MessageBox.Show(this, "Could not create the Start Menu shortcut: " + ex.Message, "Skyline Glimpse",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        UpdateShortcutButton();
    }

    private async void OnOpenDocument(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Skyline documents (*.sky)|*.sky",
            Title = "Open a Skyline document",
        };
        if (dialog.ShowDialog(this) == true)
            await OpenSkyFileAsync(dialog.FileName);
    }

    /// <summary>
    /// Read a .sky file with the installed Skyline, show its targets, and open its first result file found
    /// on disk (or measure the document's signals in the file already open).
    /// </summary>
    private async Task OpenSkyFileAsync(string path)
    {
        if (!_documentLoaded.IsCompleted)
        {
            MessageBox.Show(this, "Glimpse is still reading a document. Open another when it has finished.", "Skyline Glimpse",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (_skyline is not null && MessageBox.Show(this,
                $"Glimpse is showing the document open in Skyline. Show {Path.GetFileName(path)} instead? "
                + "Glimpse then stops following Skyline.",
                "Skyline Glimpse", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        var runner = SkylineAppRunner.Find();
        if (runner is null)
        {
            MessageBox.Show(this,
                "Glimpse reads a .sky file with Skyline, run in the background, and found no Skyline or Skyline-daily "
                + "installed for this user (no shortcut in Start Menu > MacCoss Lab, UW). Install Skyline from skyline.ms, "
                + "or open the document in Skyline and start Glimpse from its Tools menu.",
                "Skyline Glimpse", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // Pause following the Skyline that started Glimpse while the file is read; the connection is dropped only
        // once the new document is shown, so a file that cannot be read leaves Glimpse as it was.
        var previous = _skyline;
        var previousStatus = (Skyline: SkylineText.Text, Document: DocumentText.Text, Tip: DocumentText.ToolTip);
        _selectionTimer?.Stop();
        _skyCts?.Cancel();
        var cts = new CancellationTokenSource();
        _skyCts = cts;
        var loaded = new TaskCompletionSource();
        _documentLoaded = loaded.Task;
        DocumentProgress.Visibility = Visibility.Visible;
        DocumentText.Text = $"Reading {Path.GetFileName(path)} with {runner.Description}...";
        DocumentText.ToolTip = path;
        SkylineText.Text = $"Reading the document with {runner.Description}";
        App.WriteLog($"Opening {path} with {runner.Description}");
        var clock = Stopwatch.StartNew();
        try
        {
            var (document, library) = await Task.Run(() =>
            {
                var doc = SkyFileLoader.Load(path, runner, App.WriteLog, cts.Token);
                return (doc, OpenLibrary(doc.Settings, doc.Model.DocumentPath));
            }, cts.Token);
            // Now the document is this file's: stop following the Skyline that started Glimpse.
            _skyline = null;
            ShowDocument(document.Model, document.Settings, library);
            SkylineText.Text = $"Document read with {runner.Description}";
            App.WriteLog($"Document read in {clock.Elapsed.TotalSeconds:0.0} s: {DocumentText.Text}");
        }
        catch (OperationCanceledException)
        {
            KeepPrevious($"Stopped reading {Path.GetFileName(path)}.");
            return;
        }
        catch (Exception ex)
        {
            App.WriteLog($"Could not read {path}: {ex}");
            KeepPrevious($"Could not read {Path.GetFileName(path)}: {ex.Message}");
            MessageBox.Show(this, $"Could not read {Path.GetFileName(path)}:\n\n{ex.Message}", "Skyline Glimpse",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        finally
        {
            if (_skyCts == cts)
                DocumentProgress.Visibility = Visibility.Collapsed;
            loaded.TrySetResult();
        }

        if (_run is { } run)
        {
            // The open file's signals were measured against the previous document (or none).
            run.Signals = null;
            ClearSpectrum();
            RefreshChromatogram(autoscale: false);
            RefreshHeatmap(autoscale: false);
            RefreshChargeStates();   // nothing assigned until the new document is measured (if it has this file)
            await EnsureSignalsAsync(run.Index.FilePath);
        }
        else if (_openingPath is null && SkylineDocumentLoader.FirstFileToOpen(_document.ResultFiles, null)?.FilePath is { } first)
        {
            App.WriteLog($"Opening the document's first result file on disk: {first}");
            await OpenFileAsync(first);
        }
        else if (_openingPath is null && _document.ResultFiles.Count > 0)
        {
            StatusText.Text = $"None of the document's {_document.ResultFiles.Count:N0} result files was found on disk; open one with Open file....";
        }

        // The .sky was not read: keep the document shown before, and go on following the Skyline it came from.
        void KeepPrevious(string problem)
        {
            if (previous is not null)
            {
                SkylineText.Text = previousStatus.Skyline;
                DocumentText.Text = previousStatus.Document;
                DocumentText.ToolTip = previousStatus.Tip;
                StatusText.Text = problem;
                if (ReferenceEquals(_skyline, previous))
                    StartSelectionPolling(previous);
            }
            else
            {
                DocumentText.Text = problem;
                SkylineText.Text = "Standalone";
            }
        }
    }

    /// <summary>Show a document read from a .sky file: its tree, result files and settings.</summary>
    private void ShowDocument(DocumentModel model, DocumentSettings settings, ISpectralLibrary? library)
    {
        _document = model;
        _settings = settings;
        _library = library;
        _signalsGate.InputsChanged();   // a file being read measures this document once it is done
        _candidates = new SpectrumCandidates(model.Precursors, settings.IsolationScheme);
        _peakLoads.Clear();
        ClearTreeSelection();
        SetSelection(Array.Empty<DocPeptide>(), "Glimpse");
        DocumentTree.ItemsSource = model.Proteins;
        _tree.Reset();
        AddResultFiles(model);
        DocumentText.Text = $"{Path.GetFileName(model.DocumentPath)}: "
            + $"{model.Proteins.Count:N0} proteins, {model.Peptides.Count:N0} peptides, {model.Precursors.Count:N0} precursors, "
            + $"{model.TransitionCount:N0} transitions, {model.ResultFiles.Count:N0} result files"
            + (library is null ? "; no spectral library found" : $"; library {library.Name} ({library.Count:N0} spectra)")
            + $". Extraction: MS1 {settings.PrecursorTolerance.Describe()}, MS2 {settings.ProductTolerance.Describe()}.";
        DocumentText.ToolTip = model.DocumentPath;
        UpdateDocumentControls();
        _ = ClassifyMsmsAsync();   // with the document's MS/MS tolerance
    }

    /// <summary>The document's BiblioSpec library, or null when none is found or it cannot be opened.</summary>
    private static ISpectralLibrary? OpenLibrary(DocumentSettings settings, string? documentPath)
    {
        var libPath = SkylineDocumentLoader.FindLibrary(settings, documentPath);
        if (libPath is null)
            return null;
        try
        {
            return BlibLibrary.Open(libPath);
        }
        catch (Exception ex)
        {
            App.WriteLog($"Could not open library {libPath}: {ex.Message}");
            return null;
        }
    }
}
