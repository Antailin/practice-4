using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace MarketplaceDesktop;

sealed class ApiClient : IDisposable
{
    private readonly HttpClient http = new()
    {
        BaseAddress = new Uri((Environment.GetEnvironmentVariable("MARKET_API_URL") ?? "http://127.0.0.1:5074").TrimEnd('/') + "/"),
        Timeout = TimeSpan.FromSeconds(10)
    };

    public string? Token { get; set; }
    public Task<T> Get<T>(string path) => Read<T>(HttpMethod.Get, path);
    public async Task<T> Read<T>(HttpMethod method, string path, object? body = null)
    {
        using var response = await Send(method, path, body);
        return await response.Content.ReadFromJsonAsync<T>() ?? throw new UiError("Сервер вернул пустой ответ.");
    }

    public async Task Change(HttpMethod method, string path, object? body = null)
    {
        using var response = await Send(method, path, body);
    }

    private async Task<HttpResponseMessage> Send(HttpMethod method, string path, object? body)
    {
        using var request = new HttpRequestMessage(method, "api/" + path);
        if (Token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        if (body is not null) request.Content = JsonContent.Create(body);
        var response = await http.SendAsync(request);
        if (response.IsSuccessStatusCode) return response;

        using (response)
        {
            var status = response.StatusCode;
            string message = status switch
            {
                System.Net.HttpStatusCode.Unauthorized => "Неверные данные для входа или сеанс истёк. Войдите снова.",
                System.Net.HttpStatusCode.Forbidden => "У этой учётной записи нет доступа.",
                System.Net.HttpStatusCode.NotFound => "Запись не найдена.",
                _ => $"Ошибка HTTP {(int)status}."
            };
            try
            {
                var error = await response.Content.ReadFromJsonAsync<ErrorResponse>();
                if (!string.IsNullOrWhiteSpace(error?.Message)) message = error.Message;
            }
            catch (JsonException) { }
            catch (NotSupportedException) { }
            throw new UiError(message);
        }
    }

    public void Dispose() => http.Dispose();
}

sealed class UiError(string message) : Exception(message);
record ErrorResponse(string Message);
record TokenResponse(string AccessToken);
record Profile(int Id, string Login, string Role);
record Category(int Id, string Name);
record PickupPoint(int Id, string Name, string Address, bool Active)
{
    public string Display => $"{Name} — {Address}";
}

record Product(int Id, string Name, string Description, int CategoryId, string Category, decimal Price,
    string Image, int Stock, int PackSize, bool Available, double Rating, int ReviewCount)
{
    public bool CanBuy => Available && Stock > 0;
    public string AvailabilityText => CanBuy ? $"В наличии: {Stock}" : "Недоступен к покупке";
    public string PriceText => $"{Price:N2} ₽";
    public string PackText => PackSize > 1 ? $"В упаковке: {PackSize} шт." : "";
    public string RatingText => ReviewCount == 0 ? "Пока без оценок" : $"Средняя оценка: {Rating:0.##} из 5";
    public Uri? ImagePath
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Image) || Path.GetFileName(Image) != Image) return null;
            var path = Path.Combine(AppContext.BaseDirectory, "Images", Image);
            return File.Exists(path) ? new Uri(path) : null;
        }
    }
}

record Review(int Id, string Login, int Rating, string Comment)
{
    public string Title => $"{Login} · {Rating} из 5";
}
record Cart(CartLine[] Items, decimal Total);
record CartLine(int ProductId, string Name, int Quantity, decimal UnitPrice, int Stock, bool Available)
{
    public decimal Amount => Quantity * UnitPrice;
    public string AvailabilityText => Available ? $"На складе: {Stock}" : "Снят с продажи";
}
record OrderLine(int ProductId, string Name, int Quantity, decimal UnitPrice, decimal Amount);
record Order(int Id, int UserId, string Login, DateTimeOffset CreatedAt, string Status, string Method,
    string DeliveryAddress, int? PickupId, string PickupLocation, decimal Total, OrderLine[] Items)
{
    public string DateText => CreatedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm");
    public string StatusText => OrderStatuses.Label(Status);
    public string Destination => Method == "Delivery" ? DeliveryAddress : PickupLocation;
    public string MethodText => Method == "Delivery" ? "Доставка по адресу" : "Самовывоз";
}
record Choice(string Value, string Label);
static class OrderStatuses
{
    public static readonly Choice[] Options = [
        new("Placed", "Оформлен"), new("Processing", "В обработке"), new("InDelivery", "Передан в доставку"),
        new("Ready", "Готов к выдаче"), new("Received", "Получен"), new("Cancelled", "Отменён")
    ];

    public static string Label(string status) => Options.FirstOrDefault(c => c.Value == status)?.Label ?? status;
}
