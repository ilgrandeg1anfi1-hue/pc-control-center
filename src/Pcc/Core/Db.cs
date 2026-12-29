using Microsoft.Data.Sqlite;

namespace Pcc.Core;

/// SQLite store: one file in the data dir, a short-lived pooled connection per call.
public sealed class Db
{
    readonly string _cs;
    readonly string _dbPath;

    /// wait: seconds before a write gives up on another one.
    public Db(string path, int wait = 5)
    {
        _dbPath = path;
        _cs = new SqliteConnectionStringBuilder { DataSource = path, Pooling = true, DefaultTimeout = wait }.ToString();
        using var c = Open();
        Exec(c, """
            pragma journal_mode = wal;
            pragma synchronous = normal;
            create table if not exists settings(key text primary key, value text not null);
            create table if not exists sessions(hash text primary key, created integer not null, last_seen integer not null,
                confirmed_at integer not null default 0, ip text, ua text, node text);
            create table if not exists events(id integer primary key, ts integer not null, level text not null,
                kind text not null, message text not null, read integer not null default 0);
            create index if not exists events_ts on events(ts);
            create table if not exists metrics(ts integer not null, tier integer not null, key text not null, value real not null);
            create index if not exists metrics_k on metrics(key, tier, ts);
            create index if not exists metrics_tier_ts on metrics(tier, ts);
            create table if not exists jobs(id integer primary key, ts integer not null, kind text not null, title text not null,
                status text not null, exit_code integer, output text not null default '');
            create table if not exists actions(id integer primary key, name text not null, file text not null, args text not null default '');
            create table if not exists agent_projects(id integer primary key, name text not null, dir text not null,
                profile text not null default 'read');
            create table if not exists routines(id integer primary key, name text not null, trig text not null default 'manual',
                steps text not null default '[]', last_run integer);
            create table if not exists agent_tokens(id text primary key, name text not null, hash text not null unique,
                scopes text not null, created integer not null, last_used integer not null default 0);
            create table if not exists passkeys(id text primary key, node text not null, rp text not null, alg integer not null, key text not null,
                count integer not null, name text, created integer not null, last_used integer not null);
            create table if not exists share_keys(node text primary key, hash text not null, name text, created integer not null, last_used integer not null);
            create table if not exists push(session text primary key, endpoint text not null unique, key text not null, auth text not null, lang text not null, origin text not null);
            create trigger if not exists push_ends after delete on sessions begin delete from push where session=old.hash; end;
            """);
        // columns added after the first release: `create table if not exists` leaves older databases without them
        void EnsureCol(string table, string col, string def)
        {
            if ((long)Scalar($"select count(*) from pragma_table_info('{table}') where name=$c", ("$c", col))! == 0)
                Exec(c, $"alter table {table} add column {col} {def}");
        }
        EnsureCol("sessions", "node", "text");
        EnsureCol("sessions", "remember", "integer not null default 0");
        EnsureCol("events", "parts", "text");
        EnsureCol("routines", "enabled", "integer not null default 1");
        EnsureCol("routines", "icon", "text not null default 'play'");
        EnsureCol("routines", "description", "text not null default ''");
        EnsureCol("routines", "last_status", "text");
        EnsureCol("routines", "last_error", "text");
        EnsureCol("routines", "changed", "integer");
        EnsureCol("actions", "icon", "text not null default 'terminal'");
        EnsureCol("actions", "category", "text not null default 'general'");
        EnsureCol("actions", "kind", "text not null default 'program'");
        EnsureCol("actions", "config", "text not null default '{}'");
        EnsureCol("actions", "description", "text not null default ''");
    }

    public SqliteConnection Open()
    {
        var c = new SqliteConnection(_cs);
        c.Open();
        return c;
    }

    public static int Exec(SqliteConnection c, string sql, params (string, object?)[] p)
    {
        using var cmd = Cmd(c, sql, p);
        return cmd.ExecuteNonQuery();
    }

    public int Exec(string sql, params (string, object?)[] p)
    {
        using var c = Open();
        return Exec(c, sql, p);
    }

    public object? Scalar(string sql, params (string, object?)[] p)
    {
        using var c = Open();
        using var cmd = Cmd(c, sql, p);
        var v = cmd.ExecuteScalar();
        return v is DBNull ? null : v;
    }

    public List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params (string, object?)[] p)
    {
        using var c = Open();
        using var cmd = Cmd(c, sql, p);
        using var r = cmd.ExecuteReader();
        var list = new List<T>();
        while (r.Read()) list.Add(map(r));
        return list;
    }

    public void Checkpoint(bool truncate = false)
    {
        var mode = truncate ? "TRUNCATE" : "PASSIVE";
        Exec($"pragma wal_checkpoint({mode});");
    }

    public void CheckpointIfNeeded(long maxWalBytes = 1024 * 1024)
    {
        try
        {
            var wal = _dbPath + "-wal";
            if (File.Exists(wal) && new FileInfo(wal).Length >= maxWalBytes)
                Checkpoint(truncate: true);
        }
        catch { }
    }

    public string? Get(string key) => Scalar("select value from settings where key=$k", ("$k", key)) as string;

    public void Set(string key, string? value)
    {
        if (value is null) Exec("delete from settings where key=$k", ("$k", key));
        else Exec("insert into settings(key,value) values($k,$v) on conflict(key) do update set value=$v", ("$k", key), ("$v", value));
    }

    static SqliteCommand Cmd(SqliteConnection c, string sql, (string, object?)[] p)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in p) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return cmd;
    }
}
