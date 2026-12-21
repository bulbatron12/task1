using System;
using System.Collections.Generic;
using System.Configuration;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using MySqlConnector;

namespace task1
{
    internal sealed class ShopUser
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string Role { get; set; }
        public bool IsAdmin => Role == "Администратор";
        public bool CanManage => IsAdmin || Role == "Менеджер";
        public override string ToString() => Name;
    }

    internal sealed class Product
    {
        public int Id { get; set; }
        public string Category { get; set; }
        public string Subcategory { get; set; }
        public string Name { get; set; }
        public string Maker { get; set; }
        public string Description { get; set; }
        public string Materials { get; set; }
        public string Picture { get; set; }
        public decimal Price { get; set; }
        public List<StockItem> Sizes { get; } = new List<StockItem>();
    }

    internal sealed class StockItem
    {
        public int Id { get; set; }
        public Product Product { get; set; }
        public decimal Size { get; set; }
        public int Available { get; set; }
    }

    internal sealed class OrderLine
    {
        public int StockId { get; set; }
        public string Name { get; set; }
        public decimal Size { get; set; }
        public decimal Price { get; set; }
        public int Quantity { get; set; }
        public decimal Total => Quantity * Price;
    }

    internal sealed class Order
    {
        public int Id { get; set; }
        public int ClientId { get; set; }
        public string Client { get; set; }
        public DateTime Date { get; set; }
        public int Revision { get; set; }
        public int Pairs { get; set; }
        public decimal Total { get; set; }
    }

    internal sealed class ShopRepository
    {
        private MySqlConnection Open()
        {
            string password = Environment.GetEnvironmentVariable("TASK1_DB_PASSWORD");
            if (string.IsNullOrEmpty(password))
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Task1", "db-password");
                if (!File.Exists(path))
                    throw new InvalidOperationException("Для подключения к базе требуется настройка пароля MySQL.");
                var data = ProtectedData.Unprotect(Convert.FromBase64String(File.ReadAllText(path)), null,
                    DataProtectionScope.CurrentUser);
                password = Encoding.UTF8.GetString(data);
            }

            var settings = ConfigurationManager.AppSettings;
            var options = new MySqlConnectionStringBuilder
            {
                Server = Environment.GetEnvironmentVariable("TASK1_DB_HOST") ?? settings["DbHost"],
                Port = uint.Parse(Environment.GetEnvironmentVariable("TASK1_DB_PORT") ?? settings["DbPort"],
                    CultureInfo.InvariantCulture),
                Database = settings["DbSchema"],
                UserID = Environment.GetEnvironmentVariable("TASK1_DB_USER") ?? settings["DbUser"],
                Password = password,
                SslMode = MySqlSslMode.Required,
                TlsVersion = "TLS 1.2",
                ConnectionTimeout = 8,
                DefaultCommandTimeout = 15
            };
            var connection = new MySqlConnection(options.ConnectionString);
            try
            {
                connection.Open();
                return connection;
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }

        public List<Product> LoadCatalog()
        {
            const string sql = @"SELECT p.id,p.category,p.subcategory,p.name,p.manufacturer,p.description,
                p.materials,p.image_name,p.price,s.id,s.shoe_size,s.available
                FROM products p LEFT JOIN stock_items s ON s.product_id=p.id
                ORDER BY p.id,s.shoe_size";
            var products = new List<Product>();
            using (var connection = Open())
            using (var command = new MySqlCommand(sql, connection))
            using (var r = command.ExecuteReader())
            {
                Product product = null;
                while (r.Read())
                {
                    if (product == null || product.Id != r.GetInt32(0))
                    {
                        product = new Product
                        {
                            Id = r.GetInt32(0), Category = r.GetString(1), Subcategory = r.GetString(2),
                            Name = r.GetString(3), Maker = r.GetString(4), Description = r.GetString(5),
                            Materials = r.GetString(6), Picture = r.GetString(7), Price = r.GetDecimal(8)
                        };
                        products.Add(product);
                    }
                    if (!r.IsDBNull(9))
                    {
                        product.Sizes.Add(new StockItem
                        {
                            Id = r.GetInt32(9), Product = product, Size = r.GetDecimal(10), Available = r.GetInt32(11)
                        });
                    }
                }
            }
            return products;
        }

        public ShopUser FindUser(string login)
        {
            using (var connection = Open())
            using (var command = new MySqlCommand(@"SELECT id, CONCAT_WS(' ',last_name,first_name,middle_name),
                role_name FROM users WHERE login=@login", connection))
            {
                command.Parameters.AddWithValue("@login", login.Trim());
                using (var r = command.ExecuteReader())
                    return r.Read() ? ReadUser(r) : null;
            }
        }

        public List<ShopUser> LoadClients()
        {
            var users = new List<ShopUser>();
            using (var connection = Open())
            using (var command = new MySqlCommand(@"SELECT id, CONCAT_WS(' ',last_name,first_name,middle_name),
                role_name FROM users ORDER BY last_name,first_name,middle_name", connection))
            using (var r = command.ExecuteReader())
            {
                while (r.Read())
                    users.Add(ReadUser(r));
            }
            return users;
        }

        public List<Order> LoadOrders(ShopUser actor)
        {
            DemandManager(actor);
            const string sql = @"SELECT o.id,o.order_date,o.client_id,
                CONCAT_WS(' ',u.last_name,u.first_name,u.middle_name),o.revision,
                COALESCE(SUM(l.quantity),0),COALESCE(SUM(l.quantity*l.unit_price),0)
                FROM orders o JOIN users u ON u.id=o.client_id LEFT JOIN order_items l ON l.order_id=o.id
                GROUP BY o.id,o.order_date,o.client_id,u.last_name,u.first_name,u.middle_name,o.revision
                ORDER BY o.order_date DESC,o.id DESC";
            var result = new List<Order>();
            using (var connection = Open())
            using (var command = new MySqlCommand(sql, connection))
            using (var r = command.ExecuteReader())
            {
                while (r.Read())
                    result.Add(new Order
                    {
                        Id = r.GetInt32(0), Date = r.GetDateTime(1), ClientId = r.GetInt32(2),
                        Client = r.GetString(3), Revision = r.GetInt32(4),
                        Pairs = r.GetInt32(5), Total = r.GetDecimal(6)
                    });
            }
            return result;
        }

        public List<OrderLine> LoadOrderLines(ShopUser actor, int id)
        {
            DemandManager(actor);
            using (var connection = Open())
                return ReadLines(connection, null, id);
        }

        public int SaveOrder(ShopUser actor, Order existing, int client, DateTime date, List<OrderLine> lines)
        {
            if (actor == null || (!actor.CanManage && actor.Id != client) || (existing != null && !actor.IsAdmin))
                throw new InvalidOperationException("У вашей роли нет доступа к этому действию.");
            if (lines.Count == 0 || lines.Any(line => line.Quantity <= 0))
                throw new InvalidOperationException("Добавьте хотя бы одну пару обуви.");
            var requested = lines.ToDictionary(line => line.StockId);

            using (var connection = Open())
            using (var tx = connection.BeginTransaction())
            {
                int id;
                var previous = new Dictionary<int, OrderLine>();
                if (existing == null)
                {
                    using (var command = new MySqlCommand(
                        "INSERT INTO orders(client_id,order_date) VALUES (@client,@date)", connection, tx))
                    {
                        command.Parameters.AddWithValue("@client", client);
                        command.Parameters.AddWithValue("@date", date.Date);
                        command.ExecuteNonQuery();
                        id = checked((int)command.LastInsertedId);
                    }
                }
                else
                {
                    id = existing.Id;
                    using (var command = new MySqlCommand(@"UPDATE orders SET client_id=@client,order_date=@date,
                        revision=revision+1 WHERE id=@id AND revision=@revision", connection, tx))
                    {
                        command.Parameters.AddWithValue("@client", client);
                        command.Parameters.AddWithValue("@date", date.Date);
                        command.Parameters.AddWithValue("@id", id);
                        command.Parameters.AddWithValue("@revision", existing.Revision);
                        if (command.ExecuteNonQuery() != 1)
                            throw new InvalidOperationException("Заказ уже изменился. Обновите список заказов.");
                    }
                    previous = ReadLines(connection, tx, id).ToDictionary(line => line.StockId);
                }

                foreach (int stockId in requested.Keys.Union(previous.Keys).OrderBy(key => key))
                {
                    requested.TryGetValue(stockId, out var current);
                    previous.TryGetValue(stockId, out var before);
                    int change = (current?.Quantity ?? 0) - (before?.Quantity ?? 0);
                    AdjustStock(connection, tx, stockId, change, (current ?? before).Name);
                }

                RemoveLines(connection, tx, id);
                foreach (var line in lines)
                {
                    using (var command = new MySqlCommand(@"INSERT INTO order_items
                        (order_id,stock_item_id,quantity,unit_price)
                        SELECT @id,s.id,@quantity,COALESCE(@price,p.price) FROM stock_items s
                        JOIN products p ON p.id=s.product_id WHERE s.id=@stock", connection, tx))
                    {
                        command.Parameters.AddWithValue("@id", id);
                        command.Parameters.AddWithValue("@stock", line.StockId);
                        command.Parameters.AddWithValue("@quantity", line.Quantity);
                        command.Parameters.AddWithValue("@price",
                            previous.TryGetValue(line.StockId, out var old) ? (object)old.Price : DBNull.Value);
                        if (command.ExecuteNonQuery() != 1)
                            throw new InvalidOperationException("Товарная позиция больше недоступна.");
                    }
                }
                tx.Commit();
                return id;
            }
        }

        public void DeleteOrder(ShopUser actor, Order order)
        {
            DemandManager(actor);
            using (var connection = Open())
            using (var tx = connection.BeginTransaction())
            {
                using (var command = new MySqlCommand(@"SELECT revision FROM orders
                    WHERE id=@id FOR UPDATE", connection, tx))
                {
                    command.Parameters.AddWithValue("@id", order.Id);
                    var revision = command.ExecuteScalar();
                    if (revision == null || Convert.ToInt32(revision) != order.Revision)
                        throw new InvalidOperationException("Заказ уже изменился. Обновите список заказов.");
                }

                foreach (var line in ReadLines(connection, tx, order.Id).OrderBy(item => item.StockId))
                    AdjustStock(connection, tx, line.StockId, -line.Quantity, line.Name);
                using (var command = new MySqlCommand("DELETE FROM orders WHERE id=@id", connection, tx))
                {
                    command.Parameters.AddWithValue("@id", order.Id);
                    command.ExecuteNonQuery();
                }
                tx.Commit();
            }
        }

        private static void AdjustStock(MySqlConnection connection, MySqlTransaction tx, int stockId, int change, string name)
        {
            if (change == 0)
                return;
            using (var command = new MySqlCommand(@"UPDATE stock_items SET available=available-@change
                WHERE id=@id AND available>=@change", connection, tx))
            {
                command.Parameters.AddWithValue("@id", stockId);
                command.Parameters.AddWithValue("@change", change);
                if (command.ExecuteNonQuery() != 1)
                    throw new InvalidOperationException("Недостаточно пар на складе: " + name + ".");
            }
        }

        private static void RemoveLines(MySqlConnection connection, MySqlTransaction tx, int id)
        {
            using (var command = new MySqlCommand("DELETE FROM order_items WHERE order_id=@id", connection, tx))
            {
                command.Parameters.AddWithValue("@id", id);
                command.ExecuteNonQuery();
            }
        }

        private static List<OrderLine> ReadLines(MySqlConnection connection, MySqlTransaction tx, int id)
        {
            const string sql = @"SELECT s.id,p.name,s.shoe_size,l.unit_price,l.quantity FROM order_items l
                JOIN stock_items s ON s.id=l.stock_item_id JOIN products p ON p.id=s.product_id
                WHERE l.order_id=@id ORDER BY p.name,s.shoe_size";
            var result = new List<OrderLine>();
            using (var command = new MySqlCommand(sql, connection, tx))
            {
                command.Parameters.AddWithValue("@id", id);
                using (var r = command.ExecuteReader())
                {
                    while (r.Read())
                        result.Add(new OrderLine
                        {
                            StockId = r.GetInt32(0), Name = r.GetString(1), Size = r.GetDecimal(2),
                            Price = r.GetDecimal(3), Quantity = r.GetInt32(4)
                        });
                }
            }
            return result;
        }

        private static ShopUser ReadUser(MySqlDataReader r)
        {
            return new ShopUser { Id = r.GetInt32(0), Name = r.GetString(1), Role = r.GetString(2) };
        }

        private static void DemandManager(ShopUser actor)
        {
            if (actor == null || !actor.CanManage)
                throw new InvalidOperationException("Просмотр и управление заказами доступны сотрудникам.");
        }
    }
}
