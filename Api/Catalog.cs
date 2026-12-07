using System.Security.Claims;

static class Catalog
{
    private const string ProductSelect = """
        SELECT p.*,c.name AS category,COALESCE((SELECT AVG(r.rating) FROM reviews r WHERE r.product_id=p.id),0) AS rating,
        (SELECT COUNT(*) FROM reviews r WHERE r.product_id=p.id) AS review_count
        FROM products p JOIN categories c ON c.id=p.category_id
        """;

    public static ProductView Product(Sqlite sql, int id) => MapProduct(sql.One(ProductSelect + " WHERE p.id=?", id)
        ?? throw new ApiError(404, "Товар не найден."));

    public static ProductView MapProduct(Row row) => new(row.Int("id"), row.Text("name"),
        row.Text("description"), row.Int("category_id"), row.Text("category"), row.Long("price_cents") / 100m,
        row.Text("image"), row.Int("stock"), row.Int("pack_size"), row.Bool("available"),
        Math.Round(row.Double("rating"), 2), row.Int("review_count"));

    public static void Map(WebApplication app, RouteGroupBuilder customer, RouteGroupBuilder admin, Database db)
    {
        app.MapGet("/api/products", (string? search, int? categoryId, decimal? minPrice, decimal? maxPrice) =>
        {
            long? min = minPrice is null ? null : Cents(minPrice.Value, allowZero: true);
            long? max = maxPrice is null ? null : Cents(maxPrice.Value, allowZero: true);
            if (min > max) throw new ApiError(400, "Минимальная цена выше максимальной.");
            return Results.Ok(db.Read(sql => sql.Query(ProductSelect + """
                 WHERE (? IS NULL OR p.category_id=?) AND (? IS NULL OR p.price_cents>=?)
                   AND (? IS NULL OR p.price_cents<=?) ORDER BY p.id
                """, categoryId, categoryId, min, min, max, max)
                .Where(row => row.Text("name").Contains((search ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
                .Select(MapProduct).ToArray()));
        });
        app.MapGet("/api/products/{id:int}", (int id) => Results.Ok(db.Read(sql => Product(sql, id))));
        app.MapGet("/api/categories", () => Results.Ok(db.Read(sql =>
            sql.Query("SELECT * FROM categories ORDER BY id").Select(r => new { id = r.Int("id"), name = r.Text("name") }).ToArray())));
        app.MapGet("/api/pickup-points", () => Results.Ok(db.Read(sql => GetPickupPoints(sql, activeOnly: true))));
        app.MapGet("/api/products/{id:int}/reviews", (int id) => Results.Ok(db.Read(sql =>
        {
            Product(sql, id);
            return sql.Query("""
                SELECT r.*,u.login FROM reviews r JOIN users u ON u.id=r.user_id
                WHERE r.product_id=? ORDER BY r.created_at DESC,r.id DESC
                """, id).Select(r => new { id = r.Int("id"), login = r.Text("login"), rating = r.Int("rating"),
                    comment = r.Text("comment"), createdAt = r.Text("created_at") }).ToArray();
        })));
        customer.MapPut("/products/{id:int}/review", (int id, ReviewInput input, ClaimsPrincipal user) =>
        {
            if (input.Rating is < 1 or > 5) throw new ApiError(400, "Оценка должна быть от 1 до 5.");
            string comment = Required(input.Comment, "Введите отзыв (до 1000 символов).", 1000);
            db.Write(sql =>
            {
                Product(sql, id);
                int owner = Accounts.Id(user);
                string time = DateTimeOffset.UtcNow.ToString("O");
                if (sql.Execute("UPDATE reviews SET rating=?,comment=?,created_at=? WHERE product_id=? AND user_id=?",
                        input.Rating, comment, time, id, owner) == 0)
                    sql.Execute("INSERT INTO reviews(product_id,user_id,rating,comment,created_at) VALUES(?,?,?,?,?)",
                        id, owner, input.Rating, comment, time);
                return 0;
            });
            return Results.NoContent();
        });
        admin.MapDelete("/reviews/{id:int}", (int id) =>
        {
            db.Write(sql =>
            {
                if (sql.Execute("DELETE FROM reviews WHERE id=?", id) == 0) throw new ApiError(404, "Отзыв не найден.");
                return 0;
            });
            return Results.NoContent();
        });
        admin.MapPost("/products", (ProductInput input) =>
        {
            var product = SaveProduct(db, null, input);
            return Results.Created($"/api/products/{product.Id}", product);
        });
        admin.MapPut("/products/{id:int}", (int id, ProductInput input) => Results.Ok(SaveProduct(db, id, input)));
        admin.MapPost("/categories", (CategoryInput input) => Results.Json(SaveCategory(db, null, input), statusCode: 201));
        admin.MapPut("/categories/{id:int}", (int id, CategoryInput input) => Results.Ok(SaveCategory(db, id, input)));
        admin.MapGet("/pickup-points", () => Results.Ok(db.Read(sql => GetPickupPoints(sql, activeOnly: false))));
        admin.MapPost("/pickup-points", (PickupInput input) => Results.Json(SavePickup(db, null, input), statusCode: 201));
        admin.MapPut("/pickup-points/{id:int}", (int id, PickupInput input) => Results.Ok(SavePickup(db, id, input)));
    }

    private static ProductView SaveProduct(Database db, int? id, ProductInput input)
    {
        string name = Required(input.Name, "Укажите название товара (до 120 символов).", 120);
        string description = Required(input.Description, "Укажите описание (до 2000 символов).", 2000);
        long price = Cents(input.Price);
        string image = Required(input.Image, "Укажите имя файла изображения.", 100);
        if (image is "." or ".." || !image.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.')
            || Path.GetExtension(image).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png"))
            throw new ApiError(400, "Допустимо имя локального файла JPG или PNG.");
        if (input.Stock < 0 || input.PackSize < 1) throw new ApiError(400, "Проверьте остаток и размер упаковки.");
        return db.Write(sql =>
        {
            if (sql.One("SELECT id FROM categories WHERE id=?", input.CategoryId) is null)
                throw new ApiError(400, "Категория не найдена.");
            object?[] fields = [name, description, input.CategoryId, price, image, input.Stock, input.PackSize, input.Available];
            if (id is null)
            {
                sql.Execute("INSERT INTO products(name,description,category_id,price_cents,image,stock,pack_size,available) VALUES(?,?,?,?,?,?,?,?)", fields);
                return Product(sql, (int)sql.LastId);
            }
            if (sql.Execute("""
                UPDATE products SET name=?,description=?,category_id=?,price_cents=?,image=?,stock=?,pack_size=?,available=? WHERE id=?
                """, [..fields, id.Value]) == 0) throw new ApiError(404, "Товар не найден.");
            return Product(sql, id.Value);
        });
    }

    private static object SaveCategory(Database db, int? id, CategoryInput input)
    {
        string name = Required(input.Name, "Укажите название категории (до 80 символов).", 80);
        return db.Write(sql =>
        {
            if (sql.Query("SELECT id,name FROM categories").Any(r => r.Int("id") != id &&
                r.Text("name").Equals(name, StringComparison.OrdinalIgnoreCase)))
                throw new ApiError(409, "Категория с таким названием уже есть.");
            if (id is null)
            {
                sql.Execute("INSERT INTO categories(name) VALUES(?)", name);
                return new { id = (int)sql.LastId, name };
            }
            if (sql.Execute("UPDATE categories SET name=? WHERE id=?", name, id.Value) == 0)
                throw new ApiError(404, "Категория не найдена.");
            return new { id = id.Value, name };
        });
    }

    private static PickupView[] GetPickupPoints(Sqlite sql, bool activeOnly) =>
        sql.Query("SELECT * FROM pickup_points WHERE (?=0 OR active=1) ORDER BY id", activeOnly).Select(MapPickup).ToArray();

    private static PickupView SavePickup(Database db, int? id, PickupInput input)
    {
        string name = Required(input.Name, "Укажите название ПВЗ (до 100 символов).", 100);
        string address = Required(input.Address, "Укажите адрес ПВЗ (до 250 символов).", 250);
        return db.Write(sql =>
        {
            if (id is null)
            {
                sql.Execute("INSERT INTO pickup_points(name,address,active) VALUES(?,?,?)", name, address, input.Active);
                return new PickupView((int)sql.LastId, name, address, input.Active);
            }
            if (sql.Execute("UPDATE pickup_points SET name=?,address=?,active=? WHERE id=?", name, address, input.Active, id.Value) == 0)
                throw new ApiError(404, "ПВЗ не найден.");
            return new PickupView(id.Value, name, address, input.Active);
        });
    }

    private static PickupView MapPickup(Row r) => new(r.Int("id"), r.Text("name"), r.Text("address"), r.Bool("active"));

    public static string Required(string? value, string error, int max)
    {
        value = value?.Trim();
        return string.IsNullOrEmpty(value) || value.Length > max ? throw new ApiError(400, error) : value;
    }

    private static long Cents(decimal value, bool allowZero = false)
    {
        if (value < 0 || (!allowZero && value == 0) || value > 1_000_000 || decimal.Round(value, 2) != value)
            throw new ApiError(400, "Укажите корректную цену с точностью до копеек.");
        return (long)(value * 100);
    }
}

record ProductView(int Id, string Name, string Description, int CategoryId, string Category, decimal Price,
    string Image, int Stock, int PackSize, bool Available, double Rating, int ReviewCount);
record ProductInput(string? Name, string? Description, int CategoryId, decimal Price, string? Image, int Stock, int PackSize, bool Available);
record CategoryInput(string? Name);
record PickupInput(string? Name, string? Address, bool Active);
record PickupView(int Id, string Name, string Address, bool Active);
record ReviewInput(int Rating, string? Comment);
