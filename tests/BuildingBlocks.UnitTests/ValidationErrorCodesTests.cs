using BuildingBlocks.Validation;

namespace BuildingBlocks.UnitTests;

public class ValidationErrorCodesTests
{
    [Theory]
    [InlineData("NotEmptyValidator", "validation.required")]
    [InlineData("NotNullValidator", "validation.required")]
    [InlineData("MaximumLengthValidator", "validation.max_length")]
    [InlineData("EmailValidator", "validation.email")]
    [InlineData("InclusiveBetweenValidator", "validation.range")]
    [InlineData("organization.branch.code_format", "organization.branch.code_format")]
    [InlineData("PredicateValidator", "validation.invalid")]
    [InlineData(null, "validation.invalid")]
    public void FluentValidationCodes_MapToStableApiCodes(string? fluentCode, string expected) =>
        Assert.Equal(expected, ValidationErrorCodes.ToCode(fluentCode));

    [Theory]
    [InlineData("NameAr", "nameAr")]
    [InlineData("Address.City", "address.city")]
    [InlineData("Items[0].Name", "items[0].name")]
    public void PropertyNames_BecomeCamelCaseFieldNames(string propertyName, string expected) =>
        Assert.Equal(expected, ValidationErrorCodes.ToFieldName(propertyName));
}
