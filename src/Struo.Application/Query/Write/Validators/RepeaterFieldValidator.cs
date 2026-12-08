// src/Struo.Application/Query/Write/Validators/RepeaterFieldValidator.cs
using System.Reflection;
using Struo.Domain.Metadata.Models;
using Struo.Domain.Query;

namespace Struo.Application.Query;

/// <summary>
/// Repeater fields (List&lt;TChild&gt;) live on the parent entity as an ordered list of typed child
/// objects. Drop blank rows (every sub-field a request can set, so not <c>ReadOnly</c>, missing by
/// <see cref="FieldValueRules.IsMissing"/>), enforce each
/// kept row's sub-field Required / MaxLength / Select-Radio option membership / Email-Url format
/// (<see cref="FieldFormatRules"/>), and enforce the parent Required as a non-empty list.
/// Non-translatable only. A wrong-shaped element already 400s at the deserialize guard.
/// </summary>
public sealed class RepeaterFieldValidator : IFieldValidator
{
    public void ValidateAndNormalize(FieldMetadata field, PropertyInfo pi, object entity)
    {
        if (field.Fields is null) return;
        if (pi.GetValue(entity) is not System.Collections.IEnumerable rowsEnum) return;

        var cleaned = (System.Collections.IList)Activator.CreateInstance(pi.PropertyType)!;

        var rowIndex = 0;
        foreach (var row in rowsEnum)
        {
            rowIndex++;
            if (row is null) continue;

            // Blank-row detection: every sub-field a request can set is missing (null, whitespace-only text or an
            // empty Guid). A ReadOnly sub-field is computed by the row type, so it never counts.
            if (field.Fields.Where(sub => !sub.ReadOnly)
                .All(sub => FieldValueRules.IsMissing(PropertyAccessorCache.Read(row, sub.Name)))) continue;

            foreach (var sub in field.Fields)
            {
                var v = PropertyAccessorCache.Read(row, sub.Name);
                var sv = v as string;

                if (sub.Required && FieldValueRules.IsMissing(v))
                    throw FieldValueRules.FieldError(
                        field.Name, $"Repeater field '{field.Name}' row {rowIndex}: '{sub.Name}' is required.");

                if (sv is not null && sub.MaxLength is > 0 && sv.Length > sub.MaxLength.Value)
                    throw new QueryException(
                        $"Repeater field '{field.Name}' row {rowIndex}: '{sub.Name}' exceeds maximum length {sub.MaxLength}.");

                if (FieldFormatRules.Violation(sub.Interface, sub.Options, sv, sub.Required) is { } phrase)
                    throw new QueryException(
                        $"Repeater field '{field.Name}' row {rowIndex}: '{sub.Name}' {phrase}.");
            }
            cleaned.Add(row);
        }

        if (field.Required && cleaned.Count == 0)
            throw FieldValueRules.RequiredError(field.Name);
        pi.SetValue(entity, cleaned);
    }
}
