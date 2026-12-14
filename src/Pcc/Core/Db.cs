using Microsoft.Data.Sqlite;

namespace Pcc.Core;

/// SQLite store: one file in the data dir, a short-lived pooled connection per call.
public sealed class Db
{
    readonly string _cs;

    public Db(string path)
    {
        _cs = new SqliteConnectionStringBuilder { DataSource = path, Pooling = true, DefaultTimeout = 5 }.ToString();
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
            create table if not exists jobs(id integer primary key, ts integer not null, kind text not null, title text not null,
                status text not null, exit_code integer, output text not null default '');
            create table if not exists actions(id integer primary key, name text not null, file text not null, args text not null default '');
            create table if not exists agent_projects(id integer primary key, name text not null, dir text not null,
                profile text not null default 'read');
            create table if not exists routines(id integer primary key, name text not null, trig text not null default 'manual',
                steps text not null default '[]', last_run integer);
            create table if not exists agent_tokens(id text primary key, name text not null, hash text not null unique,
                scopes text not null, created integer not null, last_used integer not null default 0);
            """);
        // columns added after the first release: `create table if not exists` leaves older databases without them
        if ((long)Scalar("select count(*) from pragma_table_info('sessions') where name='node'")! == 0) Exec(c, "alter table sessions add column node text");
    }

    public SqliteConnection Open()
    {
        var c = new SqliteConnection(_cs);
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "pragma busy_timeout = 5000; pragma synchronous = normal;";
        cmd.ExecuteNonQuery();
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
