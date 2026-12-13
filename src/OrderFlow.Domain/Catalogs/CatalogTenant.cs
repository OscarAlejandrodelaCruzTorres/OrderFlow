using System.Text.RegularExpressions;

using OrderFlow.Domain.Enums;
using OrderFlow.Domain.ValueObjects;
using OrderFlow.SharedKernel.Exceptions;

namespace OrderFlow.Domain.Catalogs;

public sealed partial class CatalogTenant
{
    public int Id { get; private set; }
    public Guid PublicId { get; private set; }
    public string Slug { get; private set; } = null!;
    public string Name { get; private set; } = null!;
    public TenantModel Model { get; private set; }
    public Currency Currency { get; private set; } = null!;
    public decimal TaxRate { get; private set; }
    public TenantStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private CatalogTenant() { }

    public static CatalogTenant Create(string slug, string name, TenantModel model, string currency, decimal taxRate, TimeProvider timeProvider)
    {
        // Field → messages, the same shape as the "errors" of a 400 validation response.
        var errors = new Dictionary<string, List<string>>();

        void AddError(string field, string message)
        {
            if (!errors.TryGetValue(field, out var messages))
            {
                messages = [];
                errors[field] = messages;
            }

            messages.Add(message);
        }

        var normalizedSlug = string.IsNullOrWhiteSpace(slug) ? null : slug.Trim().ToLowerInvariant();

        if (normalizedSlug is null)
            AddError(nameof(slug), "Slug is mandatory.");
        else if (!SlugPattern().IsMatch(normalizedSlug))
            AddError(nameof(slug), "The slug must be 3 to 30 characters: lowercase letters, digits or hyphens, starting with a letter.");

        if (string.IsNullOrWhiteSpace(name))
            AddError(nameof(name), "Name is mandatory.");

        if (!Enum.IsDefined(model))
            AddError(nameof(model), "The selected tenant model is not valid.");

        if (!Currency.TryCreate(currency, out var validCurrency))
            AddError(nameof(currency), "The currency must be one of: MXN, USD.");

        if (taxRate < 0 || taxRate > 1)
            AddError(nameof(taxRate), "The tax rate must be between 0 and 1.");

        if (errors.Count > 0)
            throw new DomainValidationException(errors.ToDictionary(e => e.Key, e => e.Value.ToArray()));

        return new CatalogTenant
        {
            PublicId = Guid.NewGuid(),
            Slug = normalizedSlug!,
            Name = name.Trim(),
            Model = model,
            Currency = validCurrency!,
            TaxRate = taxRate,
            Status = model == TenantModel.Shared ? TenantStatus.Active : TenantStatus.Requested,
            // Set by the domain, not by the database (SYSUTCDATETIME()): the tenant is complete in memory before it is
            // saved, so the API can return it and events can carry it without a round trip, and tests pass a fixed
            // TimeProvider to control the clock. DateTimeOffset in UTC, as ADR 2 requires.
            CreatedAt = timeProvider.GetUtcNow()
        };
    }

    // Repeating the current state is a no-op, not an error: the caller's desired state is already reached, so retries
    // (e.g., from Salesforce) stay safe. Requested, Provisioning and Failed tenants have no usable database yet, so moving
    // them to Active or Inactive is impossible: a conflict, which F4 maps to 409. Any status added to the enum later falls
    // into the default arm and is rejected, so it never changes state by accident.
    public void Activate() =>
        Status = Status switch
        {
            TenantStatus.Active or TenantStatus.Inactive => TenantStatus.Active,
            _ => throw new DomainConflictException($"Cannot activate a tenant in status {Status}.")
        };

    public void Deactivate() =>
        Status = Status switch
        {
            TenantStatus.Active or TenantStatus.Inactive => TenantStatus.Inactive,
            _ => throw new DomainConflictException($"Cannot deactivate a tenant in status {Status}.")
        };

    // 3 to 30 characters: starts with a letter, then lowercase letters, digits or hyphens. The slug travels in URLs
    // and in the tenant claim, so it stays URL-safe without encoding.
    [GeneratedRegex("^[a-z][a-z0-9-]{2,29}$")]
    private static partial Regex SlugPattern();
}