// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using Npgsql;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

static class Store
{
    public static string Digest(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    public static async Task<List<Dictionary<string,object?>>> Query(NpgsqlConnection c, string sql, params object?[] args)
    {
        await using var cmd = new NpgsqlCommand(sql, c);
        for (int i=0; i<args.Length; i++) cmd.Parameters.AddWithValue("p"+i, args[i] ?? DBNull.Value);
        await using var reader = await cmd.ExecuteReaderAsync();
        var rows = new List<Dictionary<string,object?>>();
        while (await reader.ReadAsync())
        {
            var row = new Dictionary<string,object?>();
            for(int i=0;i<reader.FieldCount;i++) row[reader.GetName(i)] = reader.IsDBNull(i)?null:reader.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }

    public static Task Audit(NpgsqlConnection c, Guid? server, string actor, string role, string op,
        string? target, string reason, object? before, object? after, string? ip) =>
        Query(c, """
            INSERT INTO station_audit(server_id,actor,role,operation,target,reason,before_data,after_data,ip,workspace_id)
            VALUES (@p0,@p1,@p2,@p3,@p4,@p5,@p6::jsonb,@p7::jsonb,@p8::inet,
                (SELECT workspace_id FROM station_workspace_history WHERE server_id=@p0))
            """,server,actor,role,op,target,reason,JsonSerializer.Serialize(before),JsonSerializer.Serialize(after),ip);
}
