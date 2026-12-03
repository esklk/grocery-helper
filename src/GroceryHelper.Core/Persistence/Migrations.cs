namespace GroceryHelper.Core.Persistence;

/// <summary>
/// Schema versioning via PRAGMA user_version. Scripts[i] upgrades the database to version i+1.
/// Released scripts must not be changed; append a new script for schema updates.
/// </summary>
public static class Migrations
{
    public static readonly IReadOnlyList<string> Scripts = new[]
    {
        """
        CREATE TABLE categories(position INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE);
        CREATE TABLE products(
            id INTEGER PRIMARY KEY AUTOINCREMENT, name_key TEXT NOT NULL UNIQUE,
            name TEXT NOT NULL, category TEXT NOT NULL);
        CREATE TABLE dishes(id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL);
        CREATE TABLE dish_names(
            name_key TEXT PRIMARY KEY,
            dish_id INTEGER NOT NULL REFERENCES dishes(id) ON DELETE CASCADE,
            is_primary INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE ingredients(
            dish_id INTEGER NOT NULL REFERENCES dishes(id) ON DELETE CASCADE,
            position INTEGER NOT NULL, product TEXT NOT NULL,
            quantity TEXT NULL, unit TEXT NULL,
            PRIMARY KEY(dish_id, position));
        CREATE TABLE settings(k TEXT PRIMARY KEY, v TEXT NOT NULL);
        CREATE TABLE processed_updates(update_id INTEGER PRIMARY KEY);
        CREATE TABLE sessions(chat_id INTEGER PRIMARY KEY, json TEXT NOT NULL);
        """,
        """
        CREATE TABLE authorized_users(
            user_id INTEGER PRIMARY KEY,
            created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP);
        CREATE TABLE pin_enrollments(
            user_id INTEGER PRIMARY KEY,
            failed_attempts INTEGER NOT NULL DEFAULT 0,
            blocked INTEGER NOT NULL DEFAULT 0);
        """,
        """
        CREATE TABLE shopping_checklists(
            chat_id INTEGER PRIMARY KEY,
            json TEXT NOT NULL);
        """,
        """
        ALTER TABLE dish_names ADD COLUMN display_name TEXT NOT NULL DEFAULT '';
        UPDATE dish_names
        SET display_name = CASE
            WHEN is_primary = 1 THEN (SELECT name FROM dishes WHERE dishes.id = dish_names.dish_id)
            ELSE name_key
        END;
        """,
    };
}
