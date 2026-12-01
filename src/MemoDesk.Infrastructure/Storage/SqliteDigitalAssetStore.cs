using MemoDesk.Core.Domain;

namespace MemoDesk.Infrastructure.Storage;

public sealed class SqliteDigitalAssetStore(SqliteConnectionFactory connections)
{
    public IReadOnlyList<DigitalAsset> List()
    {
        using var connection = connections.Create();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, category, link, description, expiration_date, expiration_time
            FROM digital_assets
            ORDER BY expiration_date IS NULL, expiration_date, expiration_time IS NULL, expiration_time, name, id;
            """;

        using var reader = command.ExecuteReader();
        var assets = new List<DigitalAsset>();
        while (reader.Read())
        {
            DigitalAsset.TryParseLink(reader.IsDBNull(3) ? string.Empty : reader.GetString(3), out var link);
            assets.Add(new DigitalAsset(
                Guid.Parse(reader.GetString(0)),
                reader.GetString(1),
                reader.GetString(2),
                link,
                reader.GetString(4),
                reader.IsDBNull(5) ? null : SqliteMapping.ParseDate(reader.GetString(5)),
                reader.IsDBNull(6) ? null : SqliteMapping.ParseTimeOrNull(reader.GetString(6))));
        }
        return assets;
    }

    public void Add(DigitalAsset asset) => Write(asset.Id, """
        INSERT INTO digital_assets (id, name, category, link, description, expiration_date, expiration_time)
        VALUES ($id, $name, $category, $link, $description, $date, $time);
        """, values: asset);

    public bool Update(DigitalAsset asset) => Update(asset, null);

    public bool Update(DigitalAsset asset, DigitalAsset? original) => Write(asset.Id, """
        UPDATE digital_assets SET name = $name, category = $category, link = $link,
            description = $description, expiration_date = $date, expiration_time = $time
        WHERE id = $id
        """, asset, original);

    private const string DeleteSql = "DELETE FROM digital_assets WHERE id = $id";

    public bool Delete(Guid id) => Write(id, DeleteSql);

    public bool Delete(DigitalAsset original) => Write(original.Id, DeleteSql, original: original);

    private bool Write(Guid id, string sql, DigitalAsset? values = null, DigitalAsset? original = null)
    {
        using var connection = connections.Create();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$id", id.ToString("N"));
        if (values is not null) BindFields(command, values, "$");
        if (original is not null)
        {
            if (original.Id != id) throw new ArgumentException("资产 ID 不一致。", nameof(original));
            // SQLite IS compares NULLs as equal, including optional links and expiration times.
            command.CommandText += """

                AND (name, category, link, description, expiration_date, expiration_time)
                 IS ($old_name, $old_category, $old_link, $old_description, $old_date, $old_time)
                """;
            BindFields(command, original, "$old_");
        }
        return command.ExecuteNonQuery() == 1;
    }

    private static void BindFields(Microsoft.Data.Sqlite.SqliteCommand command, DigitalAsset asset, string prefix)
    {
        command.Parameters.AddWithValue(prefix + "name", asset.Name);
        command.Parameters.AddWithValue(prefix + "category", asset.Category);
        command.Parameters.AddWithValue(prefix + "link", (object?)asset.Link?.AbsoluteUri ?? DBNull.Value);
        command.Parameters.AddWithValue(prefix + "description", asset.Description);
        command.Parameters.AddWithValue(prefix + "date", SqliteMapping.ToDb(asset.ExpirationDate));
        command.Parameters.AddWithValue(prefix + "time", SqliteMapping.ToDb(asset.ExpirationTime));
    }
}
