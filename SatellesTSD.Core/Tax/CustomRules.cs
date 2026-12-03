using System.Text.Json;
using System.Text.Json.Serialization;

namespace SatellesTSD.Core.Tax;

/// <summary>The company's own word on the basic exemption for one payment type (the owner's custom rules, Seaded →
/// „Kohandatud reeglid…“): <see cref="Default"/> is the law's rule as the app applies it without a custom rule — MTA's
/// matrix column V and the card's „Maksuvaba tulu avaldus“; <see cref="On"/> applies the exemption on the type for every
/// person, the card's tick or not (only where column V allows it: MTA refuses MVT on the other types, KR_MVT rules);
/// <see cref="Off"/> never applies it on the type, whatever the card says. Written by name in the JSON, so a reordering never
/// turns one into another.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ExemptionRule>))]
public enum ExemptionRule
{
    Default,
    On,
    Off,
}

/// <summary>One custom rule in force, as the build's log, the run summary and the rules table name it: its kind
/// (<see cref="CustomRules.ExemptionKind"/>, the only one so far), the setting and the payment types it is set on, in the
/// type table's order. A record of what applied: a summary keeps it as it was.</summary>
public sealed record CustomRuleInForce(string Kind, ExemptionRule Setting, IReadOnlyList<string> TypeCodes)
{
    public bool Equals(CustomRuleInForce? other) =>
        other is not null && Kind == other.Kind && Setting == other.Setting && TypeCodes.SequenceEqual(other.TypeCodes, StringComparer.Ordinal);

    public override int GetHashCode() => HashCode.Combine(Kind, Setting, TypeCodes.Count);
}

/// <summary>A company's custom rules (the owner's configurable matrix, kept per company in the store): for now only the
/// basic exemption per payment type, built to take more kinds later — the JSON names each kind, and a kind or a setting
/// this build does not know is skipped on reading, never refused. Only what differs from the default is kept, so an empty
/// set is no custom rule at all and the app computes exactly as it did before them. The rules are applied by the engine
/// through <see cref="PayeeTaxFacts.CustomRules"/> (the payer's word travels with the payee's facts, as the card's
/// application does), so the build, the review's checks, the rules table, the simulation and the Calculator all ask one
/// rule (<see cref="ExemptionApplies"/>).</summary>
[JsonConverter(typeof(CustomRulesJsonConverter))]
public sealed class CustomRules : IEquatable<CustomRules>
{
    /// <summary>The kind of the basic-exemption rule, as the JSON and <see cref="CustomRuleInForce.Kind"/> name it.</summary>
    public const string ExemptionKind = "exemption";

    /// <summary>The JSON's shape; a later shape is still read for the kinds it shares with this one.</summary>
    public const int ShapeVersion = 1;

    private readonly SortedDictionary<string, ExemptionRule> _exemption;

    /// <summary>No custom rule: everything as the law's rule (<see cref="ExemptionRule.Default"/>).</summary>
    public static CustomRules None { get; } = new(null);

    /// <param name="exemptionByType">The exemption's setting by payment type code; a <see cref="ExemptionRule.Default"/>
    /// entry, a blank code or a setting the enum does not name is not kept.</param>
    public CustomRules(IReadOnlyDictionary<string, ExemptionRule>? exemptionByType)
    {
        _exemption = new SortedDictionary<string, ExemptionRule>(StringComparer.Ordinal);
        foreach (var (code, rule) in exemptionByType ?? new Dictionary<string, ExemptionRule>())
        {
            if (!string.IsNullOrWhiteSpace(code) && rule is ExemptionRule.On or ExemptionRule.Off)
            {
                _exemption[code.Trim()] = rule;
            }
        }
    }

    /// <summary>The exemption's settings that differ from the default, by type code (as saved: a type the table does not know
    /// or one that does not allow the exemption included — <see cref="ExemptionFor"/> is what applies).</summary>
    public IReadOnlyDictionary<string, ExemptionRule> ExemptionByType => _exemption;

    /// <summary>No setting differs from the default: no custom rule.</summary>
    public bool IsEmpty => _exemption.Count == 0;

    /// <summary>The setting as saved for a type code, <see cref="ExemptionRule.Default"/> when none is.</summary>
    public ExemptionRule Saved(string typeCode) =>
        typeCode is not null && _exemption.TryGetValue(typeCode.Trim(), out var rule) ? rule : ExemptionRule.Default;

    /// <summary>The setting that applies to a type: the saved one where the type allows the exemption (matrix column V);
    /// on a type that does not, nothing can change it — a saved <see cref="ExemptionRule.On"/> is ignored (and said,
    /// <see cref="IgnoredOn"/>), an <see cref="ExemptionRule.Off"/> changes nothing — so the default.</summary>
    public ExemptionRule ExemptionFor(PaymentType type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return type.BasicExemptionAllowed ? Saved(type.Code) : ExemptionRule.Default;
    }

    /// <summary>Whether the basic exemption is applied on a payment of the type: the type allows it (column V) and the rule
    /// says on, or says nothing and the card has the application ticked. The rest of the exemption's rules (the month's
    /// pool, MVT_610 or MVT_650 by pension age, a non-resident only from the EEA, KR_MVT_08's cap) are the engine's and
    /// apply to an „on“ type as to any other.</summary>
    public bool ExemptionApplies(PaymentType type, bool cardTick) => type.BasicExemptionAllowed && ExemptionFor(type) switch
    {
        ExemptionRule.On => true,
        ExemptionRule.Off => false,
        _ => cardTick,
    };

    /// <summary>The type codes saved as <see cref="ExemptionRule.On"/> that cannot have it — a type whose column V says no
    /// (MTA refuses MVT on it) or a code the table does not know: ignored, and the build says so
    /// (<see cref="Declare.PeriodDeclarer.CustomRuleIgnored"/>). The dialog never saves such a setting; a file edited by hand,
    /// or a later table that changed a type, can hold one.</summary>
    public IReadOnlyList<string> IgnoredOn => _exemption
        .Where(e => e.Value == ExemptionRule.On && !(PaymentTypes.TryGet(e.Key, out var type) && type!.BasicExemptionAllowed))
        .Select(e => e.Key).ToList();

    /// <summary>The rules that change something, each setting once with its types in the type table's order: „off“ first,
    /// then „on“ (the owner's example: „maksuvaba tulu väljas liikidel 50, 57; sees liigil 10“). A setting ignored or on a
    /// type where it changes nothing is not in force. Empty = no custom rule in force.</summary>
    public IReadOnlyList<CustomRuleInForce> InForce
    {
        get
        {
            var list = new List<CustomRuleInForce>();
            foreach (var setting in new[] { ExemptionRule.Off, ExemptionRule.On })
            {
                var codes = PaymentTypes.All.Where(t => ExemptionFor(t) == setting).Select(t => t.Code).ToList();
                if (codes.Count > 0)
                {
                    list.Add(new CustomRuleInForce(ExemptionKind, setting, codes));
                }
            }

            return list;
        }
    }

    /// <summary>The same rules with one type's exemption set (<see cref="ExemptionRule.Default"/> takes the type's setting away).</summary>
    public CustomRules WithExemption(string typeCode, ExemptionRule rule)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(typeCode);
        var copy = new Dictionary<string, ExemptionRule>(_exemption, StringComparer.Ordinal) { [typeCode.Trim()] = rule };
        return new CustomRules(copy);
    }

    /// <summary>The rules as the store keeps them: {"version":1,"exemption":{"10":"On","50":"Off"}}.</summary>
    public string ToJson()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            Write(writer, this);
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>The rules of a saved text; none for no text or a text that is no rules' (a store written by hand): the app then
    /// computes by the law's rule, as without custom rules. A kind or a setting this build does not know is skipped.</summary>
    public static CustomRules FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return None;
        }

        try
        {
            var reader = new Utf8JsonReader(System.Text.Encoding.UTF8.GetBytes(json));
            reader.Read();
            return Read(ref reader);
        }
        catch (JsonException)
        {
            return None;
        }
    }

    internal static void Write(Utf8JsonWriter writer, CustomRules rules)
    {
        writer.WriteStartObject();
        writer.WriteNumber("version", ShapeVersion);
        writer.WriteStartObject(ExemptionKind);
        foreach (var (code, rule) in rules._exemption)
        {
            writer.WriteString(code, rule.ToString());
        }

        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    internal static CustomRules Read(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("Custom rules are a JSON object.");
        }

        var exemption = new Dictionary<string, ExemptionRule>(StringComparer.Ordinal);
        using var document = JsonDocument.ParseValue(ref reader);
        if (document.RootElement.TryGetProperty(ExemptionKind, out var byType) && byType.ValueKind == JsonValueKind.Object)
        {
            foreach (var entry in byType.EnumerateObject())
            {
                // by name only: a number or a later setting's name is not this build's, and is skipped
                if (entry.Value.ValueKind == JsonValueKind.String && Enum.TryParse<ExemptionRule>(entry.Value.GetString(), ignoreCase: false, out var rule)
                    && Enum.IsDefined(rule) && !int.TryParse(entry.Value.GetString(), out _))
                {
                    exemption[entry.Name] = rule;
                }
            }
        }

        return new CustomRules(exemption);
    }

    public bool Equals(CustomRules? other) =>
        other is not null && _exemption.Count == other._exemption.Count && _exemption.All(e => other._exemption.TryGetValue(e.Key, out var rule) && rule == e.Value);

    public override bool Equals(object? obj) => Equals(obj as CustomRules);

    public override int GetHashCode() => _exemption.Count;

    public static bool operator ==(CustomRules? left, CustomRules? right) => left is null ? right is null : left.Equals(right);

    public static bool operator !=(CustomRules? left, CustomRules? right) => !(left == right);

    public override string ToString() => ToJson();
}

/// <summary>The rules inside a larger JSON (a line's facts snapshot): the store's own shape.</summary>
public sealed class CustomRulesJsonConverter : JsonConverter<CustomRules>
{
    public override CustomRules Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => CustomRules.Read(ref reader);

    public override void Write(Utf8JsonWriter writer, CustomRules value, JsonSerializerOptions options) => CustomRules.Write(writer, value);
}
