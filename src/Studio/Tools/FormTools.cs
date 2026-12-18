using System.Text.Json;
using PdfOmnibus.Forms;

namespace PdfOmnibus.Studio.Tools;

/// <summary>The form's fields, for the fill-in screen: name, kind, value and choices.</summary>
internal sealed class FormFieldsTool : IPdfTool
{
    public ToolInfo Info { get; } = new("form-fields", "Form fields", Categories.Forms, "List a PDF form's fields and their values.")
    {
        Output = "json",
        Hidden = true,
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        var fields = document.Form.Fields.Select(Describe).ToList();
        return Api.JsonResult(Pdf.Named(request.File, "fields", ".json"), new { fields });
    }

    private static object Describe(PdfField field) => field switch
    {
        PdfTextField text => new { name = field.Name, type = "text", value = text.Value, multiline = text.IsMultiline, maxLength = text.MaxLength, readOnly = field.IsReadOnly, required = field.IsRequired },
        PdfCheckBox box => new { name = field.Name, type = "checkbox", value = box.IsChecked ? "true" : "false", readOnly = field.IsReadOnly, required = field.IsRequired },
        PdfRadioGroup radio => new { name = field.Name, type = "radio", value = radio.Value, options = radio.Options.Select(o => new { value = o, text = o }), readOnly = field.IsReadOnly, required = field.IsRequired },
        PdfChoiceField choice => new
        {
            name = field.Name,
            type = choice.IsMultiSelect ? "multiselect" : "choice",
            value = choice.Value,
            values = choice.Values,
            editable = choice.IsEditable,
            options = choice.Options.Select(o => new { value = o.Value, text = o.Text }),
            readOnly = field.IsReadOnly,
            required = field.IsRequired,
        },
        PdfSignatureField signature => new { name = field.Name, type = "signature", value = signature.IsSigned ? "signed" : "", readOnly = true, required = field.IsRequired },
        _ => new { name = field.Name, type = "button", value = "", readOnly = true, required = false },
    };
}

/// <summary>Fills in fields by name, and perhaps flattens the form so the values can't change.</summary>
internal sealed class FillFormTool : IPdfTool
{
    public ToolInfo Info { get; } = new("fill-form", "Fill in a form", Categories.Forms, "Fill in a PDF form's fields, and flatten it if you like.")
    {
        Screen = "fill-form",
        Options =
        [
            new("values", "Values", OptionKind.Json)
            {
                Required = true,
                Widget = "form-values",
                Help = "By field name: {\"name\": \"Ada\", \"agree\": true, \"colors\": [\"red\", \"blue\"]}.",
            },
            new("flatten", "Flatten afterwards", OptionKind.Boolean) { Default = "false", Help = "The values become part of the page and can't be changed." },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        Dictionary<string, JsonElement> values = request.Json<Dictionary<string, JsonElement>>("values");
        List<string> unknown = values.Keys.Where(name => document.Form[name] is null).ToList();
        if (unknown.Count > 0)
        {
            throw new ToolException($"The form has no field {string.Join(", ", unknown.Take(5).Select(n => $"\"{n}\""))}.");
        }

        // A value the form's font can't show gets no appearance of its own: the library then asks viewers to draw it
        // (NeedAppearances). Fill one field at a time to learn which ones those are.
        bool viewerDrewBefore = document.Form.NeedAppearances;
        List<string> viewerDraws = [];
        foreach ((string name, JsonElement value) in values)
        {
            document.Form.NeedAppearances = false;
            Fill(document.Form[name]!, value);
            if (document.Form.NeedAppearances)
            {
                viewerDraws.Add(name);
            }
        }

        document.Form.NeedAppearances = viewerDrewBefore || viewerDraws.Count > 0;
        bool flatten = request.Flag("flatten");
        if (flatten && viewerDraws.Count > 0)
        {
            // Flattening keeps only what is drawn, so these values would be lost without a word.
            throw new ToolException(
                $"The form's font can't show some of the text in {string.Join(", ", viewerDraws.Take(5).Select(n => $"\"{n}\""))}, so flattening would lose it. " +
                "Fill in the form without flattening: PDF viewers then show that text in a font of their own.");
        }

        int flattened = flatten ? document.Form.Flatten() : 0;
        return Pdf.Result(Pdf.Named(request.File, "filled"), document, new { filled = values.Count, flattened, viewerDraws });
    }

    private static void Fill(PdfField field, JsonElement value)
    {
        switch (field)
        {
            case PdfTextField text:
                text.Value = Text(field, value);
                break;
            case PdfCheckBox box:
                box.IsChecked = value.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False or JsonValueKind.Null => false,
                    JsonValueKind.String => value.GetString() is "true" or "on" or "yes" or "1",
                    _ => throw new ToolException($"\"{field.Name}\" is a check box: give true or false."),
                };
                break;
            case PdfRadioGroup radio:
                radio.Value = value.ValueKind == JsonValueKind.Null ? null : Text(field, value);
                break;
            case PdfChoiceField choice when value.ValueKind == JsonValueKind.Array:
                choice.SetValues(value.EnumerateArray().Select(v => Text(field, v)).ToList());
                break;
            case PdfChoiceField choice:
                choice.Value = value.ValueKind == JsonValueKind.Null ? null : Text(field, value);
                break;
            default:
                throw new ToolException($"\"{field.Name}\" can't be filled in here.");
        }
    }

    private static string Text(PdfField field, JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
        JsonValueKind.Null => "",
        _ => throw new ToolException($"\"{field.Name}\" takes text."),
    };
}

/// <summary>Draws form fields and annotations into their pages.</summary>
internal sealed class FlattenTool : IPdfTool
{
    public ToolInfo Info { get; } = new("flatten", "Flatten", Categories.Forms, "Turn form fields and comments into part of the page, so they can't be changed.");

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        string[] warnings = document.Form.NeedAppearances
            ? ["This form leaves drawing some field values to the viewer. Values it never drew are missing from the flattened pages: check the result."]
            : [];
        int flattened = document.Flatten();
        return Pdf.Result(Pdf.Named(request.File, "flat"), document, new { flattened, warnings });
    }
}
