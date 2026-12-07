using System.Security.Claims;

var builder = WebApplication.CreateBuilder(args);
Accounts.Configure(builder);
var app = builder.Build();
Accounts.HandleErrors(app);
app.UseAuthentication();
app.UseAuthorization();

var db = new Database(builder.Configuration["Market:Database"] ?? Path.Combine(AppContext.BaseDirectory, "data", "market.db"),
    File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "schema.sql")));
var adminPassword = builder.Configuration["Market:AdminPassword"];
if (!string.IsNullOrWhiteSpace(adminPassword))
{
    Accounts.Validate("admin", adminPassword);
    db.Write(sql => sql.Execute("INSERT OR IGNORE INTO users(login,login_key,password_hash,role) VALUES(?,?,?,?)",
        "admin", "ADMIN", Accounts.Hash("admin", adminPassword), "Admin"));
}

app.MapGet("/", () => Results.Ok(new { service = "Marketplace API" }));
Accounts.MapLogin(app, db);
Accounts.MapProfile(app);
app.MapPost("/api/auth/register", (RegisterRequest input) =>
{
    var login = Accounts.Validate(input.Login, input.Password);
    if (input.Password != input.PasswordConfirmation) throw new ApiError(400, "Пароли не совпадают.");
    if (login.Equals("admin", StringComparison.OrdinalIgnoreCase)) throw new ApiError(409, "Этот логин зарезервирован.");
    var hash = Accounts.Hash(login, input.Password!);
    var id = db.Write(sql =>
    {
        Accounts.Unique(sql, login);
        sql.Execute("INSERT INTO users(login,login_key,password_hash,role) VALUES(?,?,?,?)",
            login, Accounts.Key(login), hash, "Customer");
        return sql.LastId;
    });
    return Results.Json(new { id, login, role = "Customer" }, statusCode: 201);
});

var customer = app.MapGroup("/api").RequireAuthorization();
var admin = app.MapGroup("/api/admin").RequireAuthorization(policy => policy.RequireRole("Admin"));
Catalog.Map(app, customer, admin, db);
Shopping.Map(customer, admin, db);
app.Run();

record RegisterRequest(string? Login, string? Password, string? PasswordConfirmation);
