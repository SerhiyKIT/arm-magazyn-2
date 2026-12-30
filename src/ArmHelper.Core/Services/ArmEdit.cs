using System.Globalization;

namespace ArmHelper.Core.Services;

/// <summary>Бажана зміна в ARM: <see cref="Old"/> — те, що людина бачила в програмі, коли погоджувалася.</summary>
public sealed record ArmEdit(string Code, string Title, string Old, string New)
{
    public static string PriceText(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);
}

/// <summary>Зміна, яка не потрапила у файл, і пояснення для людини.</summary>
public sealed record ArmSkip(ArmEdit Edit, string Why);
