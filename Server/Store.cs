using System.Data.Common;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace BaoLai;

public sealed class Store
{
    readonly string connection;
    readonly bool pg;
    public readonly object Gate = new();
    public string Root { get; }

    internal static string ResolveRoot(IConfiguration config, string? localRoot = null) =>
        localRoot
        ?? Environment.GetEnvironmentVariable("QLNS_DATA")
        ?? Environment.GetEnvironmentVariable("BAOLAI_DATA")
        ?? config["DataDirectory"]
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DemoQuanLyNhanSu", "Server");

    public Store(IConfiguration config, string? localRoot = null)
    {
        Root = ResolveRoot(config, localRoot);
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Path.Combine(Root, "files"));
        pg = localRoot == null && config["Database:Provider"] == "PostgreSQL";
        connection = pg
            ? config["Database:ConnectionString"] ?? ""
            : new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(Root, "hr.db"),
                ForeignKeys = true,
                DefaultTimeout = 10
            }.ToString();

        using var c = Open();
        if (!pg)
        {
            Execute(c, "PRAGMA journal_mode=WAL;");
            Execute(c, "PRAGMA synchronous=NORMAL;");
        }

        Execute(c, "CREATE TABLE IF NOT EXISTS users (id TEXT PRIMARY KEY, username TEXT UNIQUE NOT NULL, hash TEXT NOT NULL, role TEXT NOT NULL, active INTEGER NOT NULL)");
        Execute(c, "CREATE TABLE IF NOT EXISTS sessions (token TEXT PRIMARY KEY, user_id TEXT NOT NULL, expires TEXT NOT NULL)");
        Execute(c, "CREATE INDEX IF NOT EXISTS sessions_expires ON sessions(expires)");
        Execute(c, "CREATE TABLE IF NOT EXISTS records (id TEXT PRIMARY KEY, kind TEXT NOT NULL, employee_id TEXT NOT NULL, version INTEGER NOT NULL, body TEXT NOT NULL)");
        Execute(c, "CREATE INDEX IF NOT EXISTS records_kind ON records(kind)");
        Execute(c, "CREATE INDEX IF NOT EXISTS records_kind_employee ON records(kind, employee_id)");
        Execute(c, "CREATE INDEX IF NOT EXISTS records_employee ON records(employee_id)");
        Execute(c, pg
            ? "CREATE UNIQUE INDEX IF NOT EXISTS employee_code ON records (lower(body::jsonb->>'code')) WHERE kind='employees'"
            : "CREATE UNIQUE INDEX IF NOT EXISTS employee_code ON records (lower(json_extract(body,'$.code'))) WHERE kind='employees'");
        Execute(c, pg
            ? "CREATE UNIQUE INDEX IF NOT EXISTS contract_number ON records (lower(body::jsonb->>'number')) WHERE kind='contracts'"
            : "CREATE UNIQUE INDEX IF NOT EXISTS contract_number ON records (lower(json_extract(body,'$.number'))) WHERE kind='contracts'");
        Execute(c, "CREATE TABLE IF NOT EXISTS audit (id TEXT PRIMARY KEY, stamp TEXT NOT NULL, actor TEXT NOT NULL, action TEXT NOT NULL, target TEXT NOT NULL, before_json TEXT NOT NULL, after_json TEXT NOT NULL)");
        Execute(c, "CREATE INDEX IF NOT EXISTS audit_action_target ON audit(action, target)");
        Execute(c, "CREATE INDEX IF NOT EXISTS audit_stamp ON audit(stamp DESC)");
        Execute(c, "CREATE TABLE IF NOT EXISTS config (id TEXT PRIMARY KEY, body TEXT NOT NULL)");

        if (Query(c, "SELECT id FROM config WHERE id='rules'").Count == 0)
        {
            Execute(c, "INSERT INTO config(id,body) VALUES('rules',@body)",
                ("body", "{\"probationDays\":60,\"kpiRate\":0.3,\"warningDays\":60,\"termMode\":\"fixed\",\"taxRegime\":\"2026\",\"standardWorkDays\":26,\"workHoursPerDay\":8,\"insuranceCap\":46800000,\"lunchAllowanceExempt\":0}"));
        }
    }

    public DbConnection Open()
    {
        DbConnection c = pg ? new NpgsqlConnection(connection) : new SqliteConnection(connection);
        c.Open();
        if (!pg)
        {
            Execute(c, "PRAGMA busy_timeout=5000;");
        }
        return c;
    }

    public static Transaction Begin(DbConnection c) => new(c);

    public sealed class Transaction : IDisposable
    {
        readonly DbConnection c;
        bool done;

        public Transaction(DbConnection connection)
        {
            c = connection;
            Execute(c, c is NpgsqlConnection ? "BEGIN ISOLATION LEVEL SERIALIZABLE" : "BEGIN IMMEDIATE");
        }

        public void Commit()
        {
            Execute(c, "COMMIT");
            done = true;
        }

        public void Dispose()
        {
            if (done) return;
            try
            {
                Execute(c, "ROLLBACK");
            }
            catch
            {
                // Preserve the caller's original exception if the connection already rolled back or closed.
            }
        }
    }

    public static int Execute(DbConnection c, string sql, params (string, object?)[] args)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (k, v) in args)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = k;
            p.Value = v ?? DBNull.Value;
            cmd.Parameters.Add(p);
        }
        return cmd.ExecuteNonQuery();
    }

    public static List<Dictionary<string, object>> Query(DbConnection c, string sql, params (string, object?)[] args)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (k, v) in args)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = k;
            p.Value = v ?? DBNull.Value;
            cmd.Parameters.Add(p);
        }
        using var r = cmd.ExecuteReader();
        var rows = new List<Dictionary<string, object>>();
        while (r.Read())
        {
            var d = new Dictionary<string, object>(r.FieldCount);
            for (int i = 0; i < r.FieldCount; i++)
            {
                d[r.GetName(i)] = r.GetValue(i);
            }
            rows.Add(d);
        }
        return rows;
    }

    public List<JsonObject> Records(string kind)
    {
        using var c = Open();
        return Query(c, "SELECT body FROM records WHERE kind=@kind", ("kind", kind))
            .Select(r => JsonNode.Parse((string)r["body"])!.AsObject())
            .ToList();
    }

    public List<JsonObject> RecordsForEmployee(string kind, string employeeId)
    {
        using var c = Open();
        return Query(c, "SELECT body FROM records WHERE kind=@kind AND employee_id=@emp", ("kind", kind), ("emp", employeeId))
            .Select(r => JsonNode.Parse((string)r["body"])!.AsObject())
            .ToList();
    }

    public Dictionary<string, List<JsonObject>> RecordsByKind(IEnumerable<string> kinds)
    {
        var requested = kinds.Distinct(StringComparer.Ordinal).ToArray();
        var result = requested.ToDictionary(k => k, _ => new List<JsonObject>(), StringComparer.Ordinal);
        if (requested.Length == 0) return result;

        using var c = Open();
        var placeholders = requested.Select((_, index) => "@k" + index).ToArray();
        var parameters = requested.Select((k, index) => ("k" + index, (object?)k)).ToArray();
        foreach (var row in Query(c, $"SELECT kind, body FROM records WHERE kind IN ({string.Join(',', placeholders)})", parameters))
        {
            var kind = (string)row["kind"];
            if (result.TryGetValue(kind, out var list))
            {
                list.Add(JsonNode.Parse((string)row["body"])!.AsObject());
            }
        }
        return result;
    }

    public JsonObject? Record(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        using var c = Open();
        var rows = Query(c, "SELECT body FROM records WHERE id=@id", ("id", id));
        return rows.Count == 0 ? null : JsonNode.Parse((string)rows[0]["body"])!.AsObject();
    }

    public JsonObject Rules()
    {
        using var c = Open();
        return JsonNode.Parse((string)Query(c, "SELECT body FROM config WHERE id='rules'")[0]["body"])!.AsObject();
    }

    public static void Audit(DbConnection c, string actor, string action, string target, string before = "", string after = "")
    {
        Execute(c, "INSERT INTO audit VALUES(@id,@stamp,@actor,@action,@target,@before,@after)",
            ("id", Guid.NewGuid().ToString()),
            ("stamp", DateTimeOffset.UtcNow.ToString("O")),
            ("actor", actor),
            ("action", action),
            ("target", target),
            ("before", before),
            ("after", after));
    }
}
