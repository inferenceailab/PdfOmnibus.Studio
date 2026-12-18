namespace PdfOmnibus.Studio.Tools;

/// <summary>Every tool, in the order the home page lists them.</summary>
internal sealed class ToolCatalog
{
    private readonly Dictionary<string, IPdfTool> _tools;

    public ToolCatalog(Programs programs)
    {
        IPdfTool[] tools =
        [
            new MergeTool(), new SplitTool(), new OrganizeTool(), new RotateTool(), new RemovePagesTool(), new ExtractPagesTool(), new PageLabelsTool(),
            new WatermarkTool(), new StampTool(), new PageNumbersTool(), new MetadataTool(), new AttachTool(), new ExtractAttachmentsTool(),
            new CropTool(), new PageSizeTool(), new PagesPerSheetTool(), new BookletTool(),
            new RedactTool(), new ProtectTool(), new UnlockTool(), new SignTool(), new VerifySignaturesTool(), new SanitizeTool(),
            new FillFormTool(), new FlattenTool(), new FormFieldsTool(),
            new HtmlToPdfTool(), new OfficeToPdfTool(programs), new OcrTool(programs), new PdfToTextTool(), new InfoTool(),
            new PipelineTool(Find),
        ];
        All = tools;
        _tools = tools.ToDictionary(t => t.Info.Id, StringComparer.Ordinal);
    }

    public IReadOnlyList<IPdfTool> All { get; }

    public IPdfTool? Find(string id) => _tools.GetValueOrDefault(id);
}
