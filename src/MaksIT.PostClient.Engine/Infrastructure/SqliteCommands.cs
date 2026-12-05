using Microsoft.Data.Sqlite;
using LinqToDB.Data;


namespace MaksIT.PostClient.Engine.Infrastructure;


internal static class SqliteCommands {
  public static SqliteCommand Create(DataConnection db) {
    var connection = db.OpenDbConnection();
    return (SqliteCommand)connection.CreateCommand();
  }
}
