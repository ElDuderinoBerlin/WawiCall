using FluentMigrator;
using WawiCallPro.Database.Schema;

namespace WawiCallPro.Database.Migrations;

/// <summary>Lets call recovery seek to the local workstation's nonterminal call states.</summary>
[Migration(16, "Index unfinished calls by workstation and state")]
public sealed class Migration016UnfinishedCalls(DatabaseType databaseType) : ForwardOnlyMigration
{
    public override void Up()
    {
        var sql = new SchemaSql(databaseType);
        Create.Index("ix_phonecalls_workstation_state").OnTable("phonecalls").InSchema(sql.SchemaName)
            .OnColumn("workstationid").Ascending().OnColumn("state").Ascending()
            .OnColumn("startedatutc").Descending().OnColumn("id").Ascending();
    }
}
