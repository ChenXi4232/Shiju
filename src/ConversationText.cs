using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Shiju;

internal static class ConversationText
{
    private static readonly Regex ResponseAnnotationsBlock = new(
        @"<response-annotations>\s*(?<json>.*?)\s*</response-annotations>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant);

    private static readonly Regex RequestHeading = new(
        @"(?m)^[ \t]*##[ \t]*My request[ \t]*:[ \t]*\r?$",
        RegexOptions.CultureInvariant);

    private static readonly Regex AnnotationMarker = new(
        @":codex-annotation\s*\{[^}]*\}",
        RegexOptions.CultureInvariant);

    // Matches Markdown links whose destination is a local file path or file URI.
    private static readonly Regex LocalFileLink = new(
        @"\[(?<label>(?:\\.|[^\]\\\r\n])*)\]\(\s*(?:<(?<angle>[^>]+)>|(?<target>[^\s)]+))(?:\s+[^)]*)?\s*\)",
        RegexOptions.CultureInvariant);

    public static string Question(string raw)
    {
        raw ??= string.Empty;
        if(!raw.TrimStart().StartsWith("# Response annotations:",StringComparison.Ordinal)
            && !raw.Contains("<response-annotations>",StringComparison.Ordinal))
            return raw.Trim();
        var requestMatch = RequestHeading.Match(raw);

        // The wrapper and annotation payload are machine metadata; the content after
        // the request heading is the user's actual question.
        var request = requestMatch.Success?raw[(requestMatch.Index + requestMatch.Length)..]:"";
        var annotationMatch = ResponseAnnotationsBlock.Match(raw);
        var annotations = annotationMatch.Success
            ? ParseAnnotations(annotationMatch.Groups["json"].Value)
            : new List<(string Quote, string Note)>();

        var result = new StringBuilder(request.Trim());
        foreach (var (quote, note) in annotations)
        {
            if (string.IsNullOrWhiteSpace(quote) && string.IsNullOrWhiteSpace(note))
                continue;

            result.AppendLine().AppendLine().AppendLine("用户批注：");
            if (!string.IsNullOrWhiteSpace(quote))
                result.Append("对应引文：「").Append(quote.Trim()).AppendLine("」");
            if (!string.IsNullOrWhiteSpace(note))
                result.Append("批注内容：").Append(note.Trim());
        }

        return result.ToString().Trim();
    }

    public static string Answer(string raw)
    {
        if (string.IsNullOrEmpty(raw))
            return raw ?? string.Empty;

        var withoutMarkers = AnnotationMarker.Replace(raw, string.Empty);
        return LocalFileLink.Replace(withoutMarkers, match =>
        {
            var destination = match.Groups["angle"].Success
                ? match.Groups["angle"].Value
                : match.Groups["target"].Value;
            return IsLocalFileDestination(destination)
                ? match.Groups["label"].Value.Replace(@"\]", "]", StringComparison.Ordinal)
                : match.Value;
        });
    }

    private static List<(string Quote, string Note)> ParseAnnotations(string json)
    {
        var annotations = new List<(string Quote, string Note)>();
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                return annotations;

            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    continue;
                var quote = ReadString(item, "text");
                var note = ReadString(item, "annotation");
                if (!string.IsNullOrWhiteSpace(quote) || !string.IsNullOrWhiteSpace(note))
                    annotations.Add((quote, note));
            }
        }
        catch (JsonException)
        {
            // Keep the confidently identifiable request; malformed metadata is ignored.
        }

        return annotations;
    }

    private static string ReadString(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    private static bool IsLocalFileDestination(string destination)
    {
        destination = destination.Trim().TrimEnd(')', '>');
        return destination.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
            || Regex.IsMatch(destination, @"^(?:[A-Za-z]:[\\/]|\\\\|/)", RegexOptions.CultureInvariant);
    }
}
