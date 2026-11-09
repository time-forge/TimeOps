using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace TimeOps.EfCore.Extensions.Conversions;

/// <summary>
/// Stores <see cref="DateTime"/> as UTC and reads it back with <see cref="DateTimeKind.Utc"/>. SQLite returns
/// <see cref="DateTimeKind.Unspecified"/>, which would lose the "Z" in JSON; Npgsql rejects non-UTC values for
/// timestamptz.
/// </summary>
public sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    value => value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime(),
    value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
