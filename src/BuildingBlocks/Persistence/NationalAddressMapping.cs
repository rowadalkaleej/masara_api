using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SharedKernel.People;

namespace BuildingBlocks.Persistence;

/// <summary>The national address columns (students plan S8), the same wherever an address is stored.</summary>
public static class NationalAddressMapping
{
    public static void MapNationalAddress(this ComplexPropertyBuilder<NationalAddress> a)
    {
        a.Property(x => x.BuildingNumber).HasMaxLength(4).HasColumnName("AddressBuildingNumber");
        a.Property(x => x.Street).HasMaxLength(NationalAddress.NameMaxLength).HasColumnName("AddressStreet");
        a.Property(x => x.District).HasMaxLength(NationalAddress.NameMaxLength).HasColumnName("AddressDistrict");
        a.Property(x => x.City).HasMaxLength(NationalAddress.NameMaxLength).HasColumnName("AddressCity");
        a.Property(x => x.PostalCode).HasMaxLength(5).HasColumnName("AddressPostalCode");
        a.Property(x => x.AdditionalNumber).HasMaxLength(4).HasColumnName("AddressAdditionalNumber");
        a.Property(x => x.ShortCode).HasMaxLength(8).HasColumnName("AddressShortCode");
        a.Property(x => x.UnitNumber).HasMaxLength(10).HasColumnName("AddressUnitNumber");
    }
}
