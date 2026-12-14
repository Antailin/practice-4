using System.Security.Claims;

static class Shopping
{
    private const long DeliveryMinimum = 60000;
    private const string OrderSelect = """
        SELECT o.*,u.login,t.total_cents FROM orders o JOIN users u ON u.id=o.user_id
        JOIN order_totals t ON t.order_id=o.id
        """;

    public static void Map(RouteGroupBuilder customer, RouteGroupBuilder admin, Database db)
    {
        customer.MapGet("/cart", (ClaimsPrincipal user) => Results.Ok(db.Read(sql =>
        {
            var items = CartItems(sql, Accounts.Id(user)).Select(r => new CartLine(r.Int("product_id"),
                r.Text("name"), r.Int("quantity"), r.Long("price_cents") / 100m, r.Int("stock"), r.Bool("available"))).ToArray();
            return new { items, total = items.Sum(i => i.Amount) };
        })));
        customer.MapPut("/cart/{id:int}", (int id, QuantityInput input, ClaimsPrincipal user) =>
        {
            db.Write(sql => SetCart(sql, Accounts.Id(user), id, input.Quantity));
            return Results.NoContent();
        });
        customer.MapPost("/cart/{id:int}/add", (int id, QuantityInput input, ClaimsPrincipal user) =>
        {
            ValidateQuantity(input.Quantity);
            db.Write(sql =>
            {
                int owner = Accounts.Id(user);
                var existing = sql.One("SELECT quantity FROM cart WHERE user_id=? AND product_id=?", owner, id);
                return SetCart(sql, owner, id, (existing?.Int("quantity") ?? 0) + input.Quantity);
            });
            return Results.NoContent();
        });
        customer.MapDelete("/cart/{id:int}", (int id, ClaimsPrincipal user) =>
        {
            db.Write(sql => sql.Execute("DELETE FROM cart WHERE user_id=? AND product_id=?", Accounts.Id(user), id));
            return Results.NoContent();
        });

        customer.MapGet("/favorites", (ClaimsPrincipal user) => Results.Ok(db.Read(sql =>
            sql.Query("SELECT product_id FROM favorites WHERE user_id=? ORDER BY product_id", Accounts.Id(user))
                .Select(r => Catalog.Product(sql, r.Int("product_id"))).ToArray())));
        customer.MapPut("/favorites/{id:int}", (int id, ClaimsPrincipal user) =>
        {
            db.Write(sql =>
            {
                Catalog.Product(sql, id);
                return sql.Execute("INSERT OR IGNORE INTO favorites(user_id,product_id) VALUES(?,?)", Accounts.Id(user), id);
            });
            return Results.NoContent();
        });
        customer.MapDelete("/favorites/{id:int}", (int id, ClaimsPrincipal user) =>
        {
            db.Write(sql => sql.Execute("DELETE FROM favorites WHERE user_id=? AND product_id=?", Accounts.Id(user), id));
            return Results.NoContent();
        });
        customer.MapPost("/favorites/{id:int}/move-to-cart", (int id, ClaimsPrincipal user) =>
        {
            db.Write(sql =>
            {
                int owner = Accounts.Id(user);
                if (sql.One("SELECT product_id FROM favorites WHERE user_id=? AND product_id=?", owner, id) is null)
                    throw new ApiError(404, "Товара нет в избранном.");
                var line = sql.One("SELECT quantity FROM cart WHERE user_id=? AND product_id=?", owner, id);
                SetCart(sql, owner, id, (line?.Int("quantity") ?? 0) + 1);
                return sql.Execute("DELETE FROM favorites WHERE user_id=? AND product_id=?", owner, id);
            });
            return Results.NoContent();
        });

        customer.MapPost("/orders", (CheckoutInput input, ClaimsPrincipal user) =>
        {
            var order = Checkout(db, Accounts.Id(user), input);
            return Results.Created($"/api/orders/{order.Id}", order);
        });
        customer.MapGet("/orders", (bool? oldestFirst, ClaimsPrincipal user) =>
            Results.Ok(Orders(db, Accounts.Id(user), oldestFirst == true)));
        customer.MapGet("/orders/{id:int}", (int id, ClaimsPrincipal user) =>
            Results.Ok(db.Read(sql => ReadOrder(sql, id, Accounts.Id(user)))));

        admin.MapGet("/orders", (bool? oldestFirst) => Results.Ok(Orders(db, null, oldestFirst == true)));
        admin.MapGet("/orders/{id:int}", (int id) => Results.Ok(db.Read(sql => ReadOrder(sql, id, null))));
        admin.MapPatch("/orders/{id:int}/status", (int id, ChangeStatus input) =>
        {
            if (input.Status is not ("Placed" or "Processing" or "InDelivery" or "Ready" or "Received" or "Cancelled"))
                throw new ApiError(400, "Неизвестный статус.");
            return Results.Ok(db.Write(sql =>
            {
                var order = ReadOrder(sql, id, null);
                if (order.Status == input.Status) return order;
                if (order.Status is "Cancelled" or "Received") throw new ApiError(409, "Этот заказ закрыт.");
                if (input.Status == "Cancelled")
                    foreach (var item in order.Items)
                        sql.Execute("UPDATE products SET stock=stock+? WHERE id=?", item.Quantity, item.ProductId);
                sql.Execute("UPDATE orders SET status=? WHERE id=?", input.Status, id);
                return ReadOrder(sql, id, null);
            }));
        });
    }

    private static int SetCart(Sqlite sql, int owner, int id, int quantity)
    {
        ValidateQuantity(quantity);
        var product = Catalog.Product(sql, id);
        if (!product.Available || product.Stock < quantity) throw new ApiError(409, "Недостаточно товара в наличии.");
        if (sql.Execute("UPDATE cart SET quantity=? WHERE user_id=? AND product_id=?", quantity, owner, id) > 0)
            return 1;
        return sql.Execute("INSERT INTO cart(user_id,product_id,quantity) VALUES(?,?,?)", owner, id, quantity);
    }

    private static List<Row> CartItems(Sqlite sql, int owner) => sql.Query("""
        SELECT c.product_id,c.quantity,p.name,p.price_cents,p.stock,p.available
        FROM cart c JOIN products p ON p.id=c.product_id WHERE c.user_id=? ORDER BY c.product_id
        """, owner);

    private static OrderView Checkout(Database db, int owner, CheckoutInput input) => db.Write(sql =>
    {
        if (input.Method is not ("Pickup" or "Delivery")) throw new ApiError(400, "Выберите способ получения.");
        if (input.Method == "Delivery" && input.PickupId is not null)
    throw new ApiError(400, "Для доставки по адресу не нужно выбирать пункт выдачи.");
        if (input.Method == "Pickup" && !string.IsNullOrWhiteSpace(input.Address))
    throw new ApiError(400, "Для самовывоза выберите пункт выдачи без адреса доставки.");
        List<Row> lines;
        bool fromCart = input.ProductId is null && input.Quantity is null;
        if (fromCart)
        {
            lines = CartItems(sql, owner);
            if (lines.Count == 0) throw new ApiError(400, "Корзина пуста.");
        }
        else
        {
            if (input.ProductId is not int id || input.Quantity is not int quantity)
                throw new ApiError(400, "Укажите товар и количество.");
            ValidateQuantity(quantity);
            lines = sql.Query("SELECT id AS product_id,? AS quantity,name,price_cents,stock,available FROM products WHERE id=?", quantity, id);
            if (lines.Count == 0) throw new ApiError(404, "Товар не найден.");
        }

        foreach (var line in lines)
            if (!line.Bool("available") || line.Int("stock") < line.Int("quantity"))
                throw new ApiError(409, $"Недостаточно товара «{line.Text("name")}».");
        long sum = lines.Sum(r => r.Long("price_cents") * r.Int("quantity"));
        string? address = null;
        int? pickupId = null;
        string? pickupLocation = null;
        if (input.Method == "Delivery")
        {
            if (sum <= DeliveryMinimum) throw new ApiError(400, "Доставка доступна при сумме больше 600 ₽.");
            address = Catalog.Required(input.Address, "Введите адрес доставки (до 250 символов).", 250);
        }
        else
        {
            pickupId = input.PickupId;
            var point = sql.One("SELECT name,address FROM pickup_points WHERE id=? AND active=1", pickupId)
                ?? throw new ApiError(400, "Выберите действующий пункт выдачи.");
            pickupLocation = $"{point.Text("name")} — {point.Text("address")}";
        }

        sql.Execute("""
            INSERT INTO orders(user_id,created_at,status,method,delivery_address,pickup_id,pickup_location_at_purchase)
            VALUES(?,?,?,?,?,?,?)
            """, owner, DateTimeOffset.UtcNow.ToString("O"), "Placed", input.Method, address, pickupId, pickupLocation);
        long orderId = sql.LastId;
        foreach (var line in lines)
        {
            int productId = line.Int("product_id");
            int quantity = line.Int("quantity");
            sql.Execute("""
                INSERT INTO order_items(order_id,product_id,product_name_at_purchase,quantity,unit_price_cents) VALUES(?,?,?,?,?)
                """, orderId, productId, line.Text("name"), quantity, line.Long("price_cents"));
            sql.Execute("UPDATE products SET stock=stock-? WHERE id=?", quantity, productId);
        }
        if (fromCart) sql.Execute("DELETE FROM cart WHERE user_id=?", owner);
        return ReadOrder(sql, (int)orderId, owner);
    });

    private static void ValidateQuantity(int quantity)
    {
        if (quantity is < 1 or > 10000) throw new ApiError(400, "Количество должно быть от 1 до 10 000.");
    }

    private static OrderView[] Orders(Database db, int? owner, bool oldestFirst) => db.Read(sql =>
    {
        string sorting = oldestFirst ? " ORDER BY o.created_at ASC, o.id ASC" : " ORDER BY o.created_at DESC, o.id DESC";
        return sql.Query(OrderSelect + " WHERE (? IS NULL OR o.user_id=?)" + sorting, owner, owner)
            .Select(r => MapOrder(sql, r)).ToArray();
    });

    private static OrderView ReadOrder(Sqlite sql, int id, int? owner) => MapOrder(sql,
        sql.One(OrderSelect + " WHERE o.id=? AND (? IS NULL OR o.user_id=?)", id, owner, owner)
            ?? throw new ApiError(404, "Заказ не найден."));

    private static OrderView MapOrder(Sqlite sql, Row row)
    {
        int id = row.Int("id");
        var items = sql.Query("SELECT * FROM order_items WHERE order_id=? ORDER BY product_id", id)
            .Select(r => new OrderLine(r.Int("product_id"), r.Text("product_name_at_purchase"),
                r.Int("quantity"), r.Long("unit_price_cents") / 100m)).ToArray();
        return new OrderView(id, row.Int("user_id"), row.Text("login"), row.Text("created_at"), row.Text("status"),
            row.Text("method"), row.Text("delivery_address"), row.OptionalInt("pickup_id"),
            row.Text("pickup_location_at_purchase"), row.Long("total_cents") / 100m, items);
    }
}
record QuantityInput(int Quantity);
record CheckoutInput(int? ProductId, int? Quantity, string? Method, string? Address, int? PickupId);
record ChangeStatus(string? Status);
record CartLine(int ProductId, string Name, int Quantity, decimal UnitPrice, int Stock, bool Available)
{
    public decimal Amount => Quantity * UnitPrice;
}
record OrderLine(int ProductId, string Name, int Quantity, decimal UnitPrice)
{
    public decimal Amount => Quantity * UnitPrice;
}
record OrderView(int Id, int UserId, string Login, string CreatedAt, string Status, string Method,
    string DeliveryAddress, int? PickupId, string PickupLocation, decimal Total, OrderLine[] Items);
