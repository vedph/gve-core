using Fusi.Tools.Data;
using Gve.Demo.Client.Components;
using Gve.Demo.Client.Services;
using Gve.Migration;
using Gve.Text;
using Gve.Text.DTO;
using Microsoft.AspNetCore.Components;
using Proteus.Rendering;
using Proteus.Rendering.Filters;
using Radzen;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;

namespace Gve.Demo.Client.Pages;

/// <summary>
/// Snapshot page: executes operations on a base text, and displays all the
/// data in the resulting chain.
/// </summary>
/// <seealso cref="ComponentBase" />
public partial class Snapshot
{
    private enum ResultTab
    {
        Diagram,
        Texts,
        Steps,
        Operations,
        Features,
        Structure,
        Export
    }

    private string _text = "ARZDC";
    private string _operationText =
        // v1 = ARDC
        "3- [*log=\"delete Z\" reason=\"don't like Z\"]\n" +
        // v2 = AVDC (alpha)
        "2=V [*log=\"replace R with V\" *version^:=alpha]\n" +
        // v3 = ABDC
        "6=B [*log=\"replace V with B\"]\n" +
        // v4 = APDC
        "(v1:) 2=P [*log=\"replace R with P\" *version^:=beta]\n" +
        // v5 = APCD (beta)
        "4<>5\n" +
        // v6 = ABCD (gamma)
        "(v3:) 4<>5 [*log=\"swap D with C\" *version^:=gamma]";

    private IReadOnlyList<CharChainOperation> _operations = [];
    private SnapshotResult? _result;
    private string? _activeTag;
    private int? _selectedNodeId;
    private IList<CharModel> _textChars = [];
    private IList<CharModel> _deletedChars = [];

    // the input which generated the current result
    private (string Text, string Operations, bool NoTrace) _resultInput;

    private ResultTab _tab = ResultTab.Diagram;
    private DiffReference _diffReference = DiffReference.Previous;
    private bool _noTraceFeatures;
    private bool _inputHidden;
    private bool _isBusy;
    private string? _error;

    private string? _exportedText;
    private string? _renderedXml;
    private string? _mermaidUrl;

    private SnapshotVersion? ActiveVersion => _result?.GetVersion(_activeTag);

    private bool IsStale => _result != null &&
        _resultInput != (_text, _operationText, _noTraceFeatures);

    /// <summary>
    /// Called when the component is initialized: show the initial sample.
    /// </summary>
    protected override Task OnInitializedAsync() => TryRunAsync();

    #region Input
    private void SetText(string? value)
    {
        _text = (value ?? "").Replace("\r\n", "\n");
        // the characters are those of the new base text until it is run
        _activeTag = null;
        UpdateChars();
    }

    private async Task OnPresetSelectedAsync(SnapshotPreset preset)
    {
        _text = preset.BaseText.Replace("\r\n", "\n");
        _operationText = preset.OperationText.Replace("\r\n", "\n");
        await RunAsync();
    }

    private void UpdateChars()
    {
        SnapshotVersion? version = ActiveVersion;
        _textChars = version == null
            ? [.. _text.Select((c, i) => new CharModel(i + 1, i, c))]
            : [.. version.Nodes.Select((n, i) =>
                new CharModel(n.Id, i, n.Data))];
        _deletedChars = [.. version?.DeletedNodes
            .Select(n => new CharModel(n.Id, 0, n.Data)) ?? []];
    }
    #endregion

    #region Selection
    private void SetActiveTag(string? tag)
    {
        _activeTag = tag;
        UpdateChars();
    }

    private void InspectNode(int? id)
    {
        _selectedNodeId = id;
        if (id != null) _tab = ResultTab.Diagram;
    }

    private IReadOnlyList<ChainNode<char>>? GetReferenceNodes(
        SnapshotStep step) => _diffReference switch
        {
            DiffReference.Previous => step.PreviousNodes,
            DiffReference.Input => step.InputNodes,
            DiffReference.Base => _result!.Versions[0].Nodes,
            _ => null
        };

    private IReadOnlyList<ChainNode<char>>? GetReferenceNodes(
        SnapshotVersion version) => version.Step == null
            ? null
            : _diffReference == DiffReference.Previous
                ? _result!.Versions[version.Index - 1].Nodes
                : GetReferenceNodes(version.Step);
    #endregion

    #region Execution
    private void ReportError(Exception ex)
    {
        Debug.WriteLine(ex.ToString());
        _error = ex.Message;
        NotificationService.Notify(NotificationSeverity.Error, "Error",
            ex.Message);
    }

    private bool TryParse()
    {
        _error = null;
        try
        {
            _operations = string.IsNullOrWhiteSpace(_operationText)
                ? [] : [.. CharChainOperation.ParseLines(_operationText)];
            return true;
        }
        catch (Exception ex)
        {
            ReportError(ex);
            return false;
        }
    }

    private async Task<bool> TryRunAsync()
    {
        if (!TryParse()) return false;

        (string Text, string, bool NoTrace) input =
            (_text, _operationText, _noTraceFeatures);
        IReadOnlyList<CharChainOperation> operations = _operations;
        try
        {
            // this can take seconds for long texts with many operations
            _result = await Task.Run(() => SnapshotRunner.Run(input.Text,
                operations, input.NoTrace));
        }
        catch (Exception ex)
        {
            ReportError(ex);
            return false;
        }

        _resultInput = input;
        _selectedNodeId = null;
        // the last export no more corresponds to these results
        _exportedText = _renderedXml = _mermaidUrl = null;
        SetActiveTag(_result.Versions[^1].Tag);
        return true;
    }

    private void Parse()
    {
        if (!TryParse()) return;
        _tab = ResultTab.Operations;
    }

    private async Task DoBusyAsync(Func<Task> action)
    {
        if (_isBusy) return;
        try
        {
            _isBusy = true;
            StateHasChanged();
            // let the UI show the progress
            await Task.Yield();
            await action();
        }
        catch (Exception ex)
        {
            ReportError(ex);
        }
        finally
        {
            _isBusy = false;
        }
    }

    private Task RunAsync() => DoBusyAsync(TryRunAsync);

    private Task BuildRequestAsync() => DoBusyAsync(async () =>
    {
        if (!TryParse()) return;

        StringBuilder sb = new();
        sb.AppendLine("{");

        JsonSerializerOptions options = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault
        };

        // operations
        sb.AppendLine("\"operations\": [");
        int i = 0;
        foreach (CharChainOperation op in _operations)
        {
            CharChainOperationSource source = new(op);
            sb.Append(JsonSerializer.Serialize(source, options));
            if (++i < _operations.Count) sb.AppendLine(",");
        }
        sb.AppendLine("],");

        // text
        sb.AppendLine("\"text\": [");
        int n = 0;
        foreach (char c in _text)
        {
            if (n > 0) sb.AppendLine(",");
            sb.AppendLine(JsonSerializer.Serialize(new CharChainNode
            {
                Id = ++n,
                Index = n - 1,
                Label = c == ' '
                    ? "_" : DumpHelper.MapNonPrintables(c.ToString())!,
                Data = c,
                SourceTag = "v0"
            }, options));
        }
        sb.AppendLine("]").AppendLine("}");

        await ClipboardService.CopyToClipboardAsync(sb.ToString());
        NotificationService.Notify(NotificationSeverity.Info, "Info",
            "Request built and copied to clipboard");
    });

    private Task ExportAsync() => DoBusyAsync(async () =>
    {
        if (await TryRunAsync()) Export(_result!.Context);
    });

    private void Export(ChainOperationContext<char> context)
    {
        // create tree builder
        GveTextTreeBuilder builder = new()
        {
            FeatureNames =
            [
                OperationFeature.F_TRACE_SEG_IN,
                OperationFeature.F_TRACE_SEG2_IN,
                OperationFeature.F_TRACE_SEG_OUT,
                OperationFeature.F_TRACE_SEG2_OUT,
                OperationFeature.F_TRACE_DELETED
            ],
            TraceFeatureFlattening = true,
            IncludeDeleted = true,
            StagedOnly = true
        };

        // build version trees
        TreeNode<ExportedSegment> multi = builder.Build(context, [.. _operations]);

        // configure a linear merge filter to build export segments
        MergeLinearTextTreeFilter mergeFilter = new();
        mergeFilter.Configure(new MergeLinearTextTreeFilterOptions
        {
            Features =
            [
                OperationFeature.F_TRACE_SEG_OUT,
                OperationFeature.F_TRACE_SEG2_OUT,
                OperationFeature.F_TRACE_DELETED
            ],
            ValueFilters =
            [
                new MergeTextTreeFilterRepOption
                {
                    IsRegex = true,
                    Find = "^([^ ]+).*$",
                    Replace = "$1",
                }
            ]
        });

        // wrap the filter in a multi-text tree filter and apply it
        CompositeTextTreeFilter filter = new()
        {
            Component = mergeFilter
        };
        multi = filter.Apply(multi, context);

        GveRendererContext rendContext = new()
        {
            OpContext = context,
            Operations = [.. _operations]
        };

        // create tree renderer
        GveSabaCompositeTextTreeRenderer composite = new()
        {
            Component = new GveSabaTextTreeRenderer()
        };
        composite.Configure(new GveSabaCompositeTextTreeRendererOptions
        {
            PreferredTag = "$last"
        });

        // render the tree
        XElement? result = composite.Render(multi, rendContext);
        _exportedText = result?.ToString();
        // https://github.com/Guyiming/Highlight.Blazor
        _renderedXml = WebUtility.HtmlEncode(_exportedText);

        // build a mermaid diagram
        string mermaid = MermaidHelper.TreeToMermaid(multi, yx: true,
            defaultLabel: "");
        _mermaidUrl = MermaidHelper.BuildMermaidLiveUrl(mermaid);
        _tab = ResultTab.Export;
    }

    private Task CopyExportAsync() => DoBusyAsync(async () =>
    {
        await ClipboardService.CopyToClipboardAsync(_exportedText!);
        NotificationService.Notify(NotificationSeverity.Info, "Info",
            "Rendered text copied");
    });
    #endregion
}
