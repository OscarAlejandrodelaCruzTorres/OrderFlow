using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;

namespace OrderFlow.Domain.ValueObjects;

/// <summary>
/// Currency a tenant can operate and bill in. Always valid once created: one of the supported ISO 4217 codes, stored in
/// uppercase. Two instances with the same code are equal (record equality), so "MXN" == "MXN" without comparing strings
/// by hand.
/// </summary>
public sealed record Currency
{
    // get only, no init: a `with` expression cannot change the code and skip the validation.
    public string Code { get; }

    private Currency(string code) => Code = code;

    // The currencies OrderFlow can operate and bill in, not every ISO 4217 code: a valid code we cannot invoice is still
    // invalid for a tenant. Salesforce multi-currency must enable the same list. Add one when the business decides to.
    private static readonly FrozenSet<string> SupportedCodes =
        new[] { "MXN", "USD" }.ToFrozenSet(StringComparer.Ordinal);

    // Lenient on input, strict on what it stores: " mxn " becomes "MXN"; anything that is not a supported code is
    // rejected, including valid ISO codes such as "EUR" until the business adds them.
    public static bool TryCreate(string? code, [NotNullWhen(true)] out Currency? currency)
    {
        currency = null;

        if (string.IsNullOrWhiteSpace(code))
            return false;

        var normalized = code.Trim().ToUpperInvariant();
        if (!SupportedCodes.Contains(normalized))
            return false;

        currency = new Currency(normalized);
        return true;
    }

    public override string ToString() => Code;
}