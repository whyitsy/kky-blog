using System.Data;
using System.Text;
using Blog.Domain.Entities;
using Blog.Domain.IRepository;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Blog.Infrastructure.Persistence.Repositories
{
    /// <summary>
    /// 访问事件写仓储：批量 <c>INSERT ... ON CONFLICT ("EventId") DO NOTHING</c>（幂等以 DB 唯一约束为准），
    /// 以及按保留期分批删除（同时删除原始 IP）。
    /// </summary>
    public class AnalyticsEventRepository : IAnalyticsEventRepository
    {
        private sealed record ColumnSpec(string Name, NpgsqlDbType Type, Func<AnalyticsEvent, object?> Selector);

        private static readonly ColumnSpec[] Columns =
        [
            new("EventId", NpgsqlDbType.Uuid, e => e.EventId),
            new("EventType", NpgsqlDbType.Varchar, e => e.EventType),
            new("OccurredAt", NpgsqlDbType.TimestampTz, e => e.OccurredAt.ToUniversalTime()),
            new("ClientAt", NpgsqlDbType.TimestampTz, e => e.ClientAt?.ToUniversalTime()),
            new("ViewId", NpgsqlDbType.Uuid, e => e.ViewId),
            new("VisitorId", NpgsqlDbType.Uuid, e => e.VisitorId),
            new("RouteName", NpgsqlDbType.Varchar, e => e.RouteName),
            new("TargetType", NpgsqlDbType.Varchar, e => e.TargetType),
            new("TargetId", NpgsqlDbType.Uuid, e => e.TargetId),
            new("TargetSlug", NpgsqlDbType.Varchar, e => e.TargetSlug),
            new("Path", NpgsqlDbType.Varchar, e => e.Path),
            new("SearchId", NpgsqlDbType.Uuid, e => e.SearchId),
            new("SourceType", NpgsqlDbType.Varchar, e => e.SourceType),
            new("SourceDetail", NpgsqlDbType.Varchar, e => e.SourceDetail),
            new("ReferrerHost", NpgsqlDbType.Varchar, e => e.ReferrerHost),
            new("ReferrerUrl", NpgsqlDbType.Varchar, e => e.ReferrerUrl),
            new("UtmSource", NpgsqlDbType.Varchar, e => e.UtmSource),
            new("UtmMedium", NpgsqlDbType.Varchar, e => e.UtmMedium),
            new("UtmCampaign", NpgsqlDbType.Varchar, e => e.UtmCampaign),
            new("UtmTerm", NpgsqlDbType.Varchar, e => e.UtmTerm),
            new("UtmContent", NpgsqlDbType.Varchar, e => e.UtmContent),
            new("DeviceType", NpgsqlDbType.Varchar, e => e.DeviceType),
            new("Browser", NpgsqlDbType.Varchar, e => e.Browser),
            new("Os", NpgsqlDbType.Varchar, e => e.Os),
            new("IsBot", NpgsqlDbType.Boolean, e => e.IsBot),
            new("IpAddress", NpgsqlDbType.Varchar, e => e.IpAddress),
            new("Country", NpgsqlDbType.Varchar, e => e.Country),
            new("Region", NpgsqlDbType.Varchar, e => e.Region),
            new("City", NpgsqlDbType.Varchar, e => e.City),
            new("DwellMs", NpgsqlDbType.Integer, e => e.DwellMs),
            new("MaxScrollPercent", NpgsqlDbType.Smallint, e => e.MaxScrollPercent),
            new("Properties", NpgsqlDbType.Jsonb, e => e.Properties),
        ];

        private readonly BlogDbContext _context;

        public AnalyticsEventRepository(BlogDbContext context)
        {
            _context = context;
        }

        public async Task<int> InsertIgnoringDuplicatesAsync(
            IReadOnlyCollection<AnalyticsEvent> events, CancellationToken cancellationToken = default)
        {
            if (events.Count == 0) return 0;

            var sql = new StringBuilder();
            sql.Append("INSERT INTO \"AnalyticsEvents\" (");
            sql.AppendJoin(", ", Columns.Select(c => "\"" + c.Name + "\""));
            sql.Append(") VALUES ");

            var parameters = new List<NpgsqlParameter>(events.Count * Columns.Length);
            var rowIndex = 0;
            foreach (var item in events)
            {
                if (rowIndex > 0) sql.Append(", ");
                sql.Append('(');
                for (var col = 0; col < Columns.Length; col++)
                {
                    if (col > 0) sql.Append(", ");
                    var parameterName = $"p{rowIndex}_{col}";
                    sql.Append('@').Append(parameterName);
                    var spec = Columns[col];
                    parameters.Add(new NpgsqlParameter(parameterName, spec.Type)
                    {
                        Value = spec.Selector(item) ?? DBNull.Value,
                    });
                }
                sql.Append(')');
                rowIndex++;
            }

            sql.Append(" ON CONFLICT (\"EventId\") DO NOTHING");

            var connection = (NpgsqlConnection)_context.Database.GetDbConnection();
            var shouldClose = connection.State != ConnectionState.Open;
            if (shouldClose) await connection.OpenAsync(cancellationToken);
            try
            {
                await using var command = new NpgsqlCommand(sql.ToString(), connection);
                command.Parameters.AddRange(parameters.ToArray());
                return await command.ExecuteNonQueryAsync(cancellationToken);
            }
            finally
            {
                if (shouldClose) await connection.CloseAsync();
            }
        }

        public async Task<int> DeleteOlderThanAsync(
            DateTimeOffset cutoff, int batchSize, CancellationToken cancellationToken = default)
        {
            const string sql = """
                DELETE FROM "AnalyticsEvents"
                WHERE "Id" IN (
                    SELECT "Id" FROM "AnalyticsEvents"
                    WHERE "OccurredAt" < @cutoff
                    ORDER BY "OccurredAt"
                    LIMIT @batchSize
                )
                """;

            var connection = (NpgsqlConnection)_context.Database.GetDbConnection();
            var shouldClose = connection.State != ConnectionState.Open;
            if (shouldClose) await connection.OpenAsync(cancellationToken);
            try
            {
                await using var command = new NpgsqlCommand(sql, connection);
                command.Parameters.Add(new NpgsqlParameter("cutoff", NpgsqlDbType.TimestampTz)
                {
                    Value = cutoff.ToUniversalTime(),
                });
                command.Parameters.Add(new NpgsqlParameter("batchSize", NpgsqlDbType.Integer)
                {
                    Value = batchSize,
                });
                return await command.ExecuteNonQueryAsync(cancellationToken);
            }
            finally
            {
                if (shouldClose) await connection.CloseAsync();
            }
        }
    }
}
