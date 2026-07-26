using System.Data;
using Dapper;

namespace AccountingApi.Data;

/// <summary>
/// Dapper has no built-in mapping for DateOnly/DateOnly? against
/// Microsoft.Data.SqlClient -- without these, any query parameter or column
/// of type DateOnly throws at runtime (not something a compiler catches, and
/// this schema uses DateOnly extensively: EntryDate, ContractStartDate,
/// TransactionDate, every report's asOfDate/fromDate/toDate, ...). SQL
/// Server's DATE type round-trips through ADO.NET as DateTime, so these
/// just convert on the way in and out.
/// </summary>
public class DateOnlyTypeHandler : SqlMapper.TypeHandler<DateOnly>
{
    public override void SetValue(IDbDataParameter parameter, DateOnly value)
    {
        parameter.DbType = DbType.Date;
        parameter.Value = value.ToDateTime(TimeOnly.MinValue);
    }

    public override DateOnly Parse(object value) => DateOnly.FromDateTime((DateTime)value);
}

public class NullableDateOnlyTypeHandler : SqlMapper.TypeHandler<DateOnly?>
{
    public override void SetValue(IDbDataParameter parameter, DateOnly? value)
    {
        parameter.DbType = DbType.Date;
        parameter.Value = value.HasValue ? value.Value.ToDateTime(TimeOnly.MinValue) : DBNull.Value;
    }

    public override DateOnly? Parse(object value) => value is null or DBNull ? null : DateOnly.FromDateTime((DateTime)value);
}

public static class DapperTypeHandlerRegistration
{
    public static void RegisterAll()
    {
        SqlMapper.AddTypeHandler(new DateOnlyTypeHandler());
        SqlMapper.AddTypeHandler(new NullableDateOnlyTypeHandler());
    }
}
