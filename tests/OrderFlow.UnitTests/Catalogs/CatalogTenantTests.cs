using OrderFlow.Domain.Catalogs;
using OrderFlow.Domain.Enums;
using OrderFlow.SharedKernel.Exceptions;
using OrderFlow.UnitTests.Support;

namespace OrderFlow.UnitTests.Catalogs;

public sealed class CatalogTenantTests
{
    private static readonly DateTimeOffset FixedNow = new(2024, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly FixedTimeProvider Clock = new(FixedNow);

    // A valid tenant by default: each test changes only the value it is about, so it reads as that one rule.
    private static CatalogTenant CreateTenant(
        string slug = "acme", string name = "Acme", TenantModel model = TenantModel.Shared,
        string currency = "MXN", decimal taxRate = 0.16m) =>
        CatalogTenant.Create(slug, name, model, currency, taxRate, Clock);

    [Fact]
    public void CreateWithValidDataNormalizesAndActivatesSharedTenant()
    {
        // Arrange: messy but valid input, to prove normalization.
        const string slug = "  Acme  ";
        const string name = "  Acme Corp  ";
        const string currency = " mxn ";

        // Act
        var tenant = CreateTenant(slug: slug, name: name, currency: currency);

        // Assert
        Assert.NotEqual(Guid.Empty, tenant.PublicId);
        Assert.Equal("acme", tenant.Slug);
        Assert.Equal("Acme Corp", tenant.Name);
        Assert.Equal(TenantModel.Shared, tenant.Model);
        Assert.Equal("MXN", tenant.Currency.Code);
        Assert.Equal(0.16m, tenant.TaxRate);
        Assert.Equal(TenantStatus.Active, tenant.Status);
        Assert.Equal(FixedNow, tenant.CreatedAt);
    }

    [Fact]
    public void CreateWithDedicatedModelStartsAsRequested()
    {
        // Act
        var tenant = CreateTenant(model: TenantModel.Dedicated);

        // Assert: a dedicated tenant has no database yet, so it is not active until F4 provisions it.
        Assert.Equal(TenantStatus.Requested, tenant.Status);
    }

    [Theory]
    [InlineData("")]                                   // mandatory
    [InlineData("ab")]                                 // too short
    [InlineData("abcdefghijabcdefghijabcdefghija")]    // 31 characters: too long
    [InlineData("1acme")]                              // starts with a digit
    [InlineData("acme_corp")]                          // underscore not allowed
    public void CreateWithInvalidSlugThrowsSlugError(string slug)
    {
        // Act & Assert
        var exception = Assert.Throws<DomainValidationException>(() => CreateTenant(slug: slug));
        Assert.Contains("slug", exception.Errors.Keys);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void CreateWithInvalidNameThrowsNameError(string name)
    {
        // Act & Assert
        var exception = Assert.Throws<DomainValidationException>(() => CreateTenant(name: name));
        Assert.Contains("name", exception.Errors.Keys);
    }

    [Theory]
    [InlineData((TenantModel)0)]     // the enum has no 0 on purpose: an unset value is invalid
    [InlineData((TenantModel)99)]    // not defined
    public void CreateWithInvalidModelThrowsModelError(TenantModel model)
    {
        // Act & Assert
        var exception = Assert.Throws<DomainValidationException>(() => CreateTenant(model: model));
        Assert.Contains("model", exception.Errors.Keys);
    }

    [Theory]
    [InlineData("")]
    [InlineData("123")]
    [InlineData("EUR")]    // a real ISO code, but not one OrderFlow supports
    public void CreateWithInvalidCurrencyThrowsCurrencyError(string currency)
    {
        // Act & Assert
        var exception = Assert.Throws<DomainValidationException>(() => CreateTenant(currency: currency));
        Assert.Contains("currency", exception.Errors.Keys);
    }

    // Attributes cannot hold decimals, so the values arrive as double and are converted.
    [Theory]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    public void CreateWithTaxRateOutOfRangeThrowsTaxRateError(double taxRate)
    {
        // Act & Assert
        var exception = Assert.Throws<DomainValidationException>(() => CreateTenant(taxRate: (decimal)taxRate));
        Assert.Contains("taxRate", exception.Errors.Keys);
    }

    [Theory]
    [InlineData(0.0)]    // the edges are where < and <= get mixed up
    [InlineData(1.0)]
    public void CreateWithTaxRateOnTheEdgeIsValid(double taxRate)
    {
        // Act
        var tenant = CreateTenant(taxRate: (decimal)taxRate);

        // Assert
        Assert.Equal((decimal)taxRate, tenant.TaxRate);
    }

    [Fact]
    public void CreateWithEveryFieldInvalidReportsAllErrorsAtOnce()
    {
        // Act
        var exception = Assert.Throws<DomainValidationException>(() =>
            CreateTenant(slug: "", name: "", model: (TenantModel)99, currency: "EUR", taxRate: 1.5m));

        // Assert: one exception with every field, so the client can fix them all in one round trip.
        Assert.Equal(5, exception.Errors.Count);
        Assert.Contains("slug", exception.Errors.Keys);
        Assert.Contains("name", exception.Errors.Keys);
        Assert.Contains("model", exception.Errors.Keys);
        Assert.Contains("currency", exception.Errors.Keys);
        Assert.Contains("taxRate", exception.Errors.Keys);
    }

    [Fact]
    public void DeactivateWhenActiveSetsInactive()
    {
        // Arrange
        var tenant = CreateTenant();

        // Act
        tenant.Deactivate();

        // Assert
        Assert.Equal(TenantStatus.Inactive, tenant.Status);
    }

    [Fact]
    public void ActivateWhenInactiveSetsActive()
    {
        // Arrange
        var tenant = CreateTenant();
        tenant.Deactivate();

        // Act
        tenant.Activate();

        // Assert
        Assert.Equal(TenantStatus.Active, tenant.Status);
    }

    [Fact]
    public void ActivateWhenAlreadyActiveIsNoOp()
    {
        // Arrange
        var tenant = CreateTenant();

        // Act: a retry; it must not throw.
        tenant.Activate();

        // Assert
        Assert.Equal(TenantStatus.Active, tenant.Status);
    }

    [Fact]
    public void DeactivateWhenAlreadyInactiveIsNoOp()
    {
        // Arrange
        var tenant = CreateTenant();
        tenant.Deactivate();

        // Act: a retry; it must not throw.
        tenant.Deactivate();

        // Assert
        Assert.Equal(TenantStatus.Inactive, tenant.Status);
    }

    [Fact]
    public void ActivateWhenRequestedThrowsConflictAndKeepsStatus()
    {
        // Arrange: a dedicated tenant starts as Requested, with no database yet.
        var tenant = CreateTenant(model: TenantModel.Dedicated);

        // Act & Assert: the rule is that it throws and nothing changes, not the wording of the message.
        Assert.Throws<DomainConflictException>(tenant.Activate);
        Assert.Equal(TenantStatus.Requested, tenant.Status);
    }

    [Fact]
    public void DeactivateWhenRequestedThrowsConflictAndKeepsStatus()
    {
        // Arrange
        var tenant = CreateTenant(model: TenantModel.Dedicated);

        // Act & Assert
        Assert.Throws<DomainConflictException>(tenant.Deactivate);
        Assert.Equal(TenantStatus.Requested, tenant.Status);
    }
}