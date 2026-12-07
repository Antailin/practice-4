using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MarketplaceDesktop;

public partial class MainWindow : Window
{
    private readonly ApiClient api = new();
    private Profile? profile;
    private bool busy;
    private decimal cartTotal;
    private bool IsAdmin => profile?.Role == "Admin";

    public MainWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await Run(async () =>
        {
            await LoadCategories();
            await LoadCatalog();
        });
        Closed += (_, _) => api.Dispose();
    }

    private async Task Run(Func<Task> action)
    {
        if (busy) return;
        busy = true;
        Feedback.Text = "";
        Tabs.IsEnabled = false;
        Cursor = System.Windows.Input.Cursors.Wait;
        try { await action(); }
        catch (UiError error) { ShowError(error.Message); }
        catch (HttpRequestException) { ShowError("Нет связи с API. Проверьте, что сервер запущен."); }
        catch (TaskCanceledException) { ShowError("Сервер не ответил вовремя."); }
        catch (JsonException) { ShowError("Ответ сервера не удалось прочитать."); }
        finally
        {
            busy = false;
            Tabs.IsEnabled = true;
            Cursor = null;
        }
    }

    private void ShowError(string message)
    {
        Feedback.Foreground = Brushes.Firebrick;
        Feedback.Text = message;
    }

    private void Success(string message)
    {
        Feedback.Foreground = (Brush)FindResource("Green");
        Feedback.Text = message;
    }

    private async void Filter_Click(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        await LoadCategories();
        await LoadCatalog();
    });

    private async Task LoadCategories()
    {
        var previous = (CategoryFilter.SelectedItem as Category)?.Id ?? 0;
        var categories = await api.Get<Category[]>("categories");
        var filters = new[] { new Category(0, "Все категории") }.Concat(categories).ToArray();
        CategoryFilter.ItemsSource = filters;
        CategoryFilter.SelectedItem = filters.FirstOrDefault(c => c.Id == previous) ?? filters[0];
    }

    private async Task LoadCatalog(int? selectedId = null, bool resetFilters = false)
    {
        if (resetFilters)
        {
            SearchBox.Clear();
            MinPriceBox.Clear();
            MaxPriceBox.Clear();
            CategoryFilter.SelectedIndex = 0;
        }
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(SearchBox.Text)) query.Add("search=" + Uri.EscapeDataString(SearchBox.Text.Trim()));
        if (CategoryFilter.SelectedItem is Category { Id: > 0 } filter) query.Add($"categoryId={filter.Id}");
        AddPriceFilter(MinPriceBox.Text, "minPrice", query);
        AddPriceFilter(MaxPriceBox.Text, "maxPrice", query);
        var products = await api.Get<Product[]>("products" + (query.Count == 0 ? "" : "?" + string.Join("&", query)));
        var currentId = selectedId ?? (CatalogList.SelectedItem as Product)?.Id;
        CatalogList.ItemsSource = products;
        CatalogList.SelectedItem = products.FirstOrDefault(p => p.Id == currentId) ?? products.FirstOrDefault();
        await LoadProduct();
        if (products.Length == 0) Success("По этим условиям товары не найдены.");
    }

    private async void Product_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && e.Source == CatalogList) await Run(LoadProduct);
    }

    private async Task LoadProduct()
    {
        var product = CatalogList.SelectedItem as Product;
        ProductPane.DataContext = product;
        ProductPane.Visibility = Visible(product is not null);
        Reviews.ItemsSource = null;
        if (product is null) return;
        var reviews = await api.Get<Review[]>($"products/{product.Id}/reviews");
        if (!ReferenceEquals(CatalogList.SelectedItem, product)) return;
        Reviews.ItemsSource = reviews;
        EmptyReviews.Visibility = Visible(reviews.Length == 0);
    }

    private async void SignIn_Click(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        var dialog = new FormDialog(this, "Вход", "Войти");
        var login = dialog.Text("Логин");
        var password = dialog.Password("Пароль");
        if (dialog.ShowDialog() != true) return;
        await LogIn(login.Text, password.Password);
    });

    private async void Register_Click(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        var dialog = new FormDialog(this, "Регистрация", "Создать аккаунт");
        var login = dialog.Text("Логин");
        var password = dialog.Password("Пароль (от 8 символов)");
        var confirmation = dialog.Password("Повторите пароль");
        if (dialog.ShowDialog() != true) return;
        await api.Change(HttpMethod.Post, "auth/register", new
        {
            login = login.Text, password = password.Password, passwordConfirmation = confirmation.Password
        });
        await LogIn(login.Text, password.Password);
    });

    private async Task LogIn(string login, string password)
    {
        var token = await api.Read<TokenResponse>(HttpMethod.Post, "auth/login", new { login, password });
        api.Token = token.AccessToken;
        try { profile = await api.Get<Profile>("auth/me"); }
        catch { api.Token = null; throw; }
        UpdateSession();
        Success($"Вы вошли как {profile.Login}.");
    }

    private void SignOut_Click(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        profile = null;
        api.Token = null;
        Tabs.SelectedItem = CatalogTab;
        CartGrid.ItemsSource = FavoritesGrid.ItemsSource = OrdersGrid.ItemsSource = AdminOrders.ItemsSource = null;
        UpdateSession();
        Success("Вы вышли из аккаунта.");
    }

    private void UpdateSession()
    {
        bool signedIn = profile is not null;
        SessionLabel.Text = profile is null ? "Гость" : profile.Login + (IsAdmin ? " · Администратор" : "");
        SignInButton.Visibility = RegisterButton.Visibility = Visible(!signedIn);
        SignOutButton.Visibility = ProductActions.Visibility = ReviewButton.Visibility =
            CartTab.Visibility = FavoritesTab.Visibility = OrdersTab.Visibility = Visible(signedIn);
        AdminTab.Visibility = ReviewDeleteButton.Visibility = Visible(IsAdmin);
    }

    private async void Tabs_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && e.Source == Tabs) await Run(async () =>
        {
            if (Tabs.SelectedItem == CatalogTab) await LoadCatalog();
            else if (Tabs.SelectedItem == CartTab) await LoadCart();
            else if (Tabs.SelectedItem == FavoritesTab) await LoadFavorites();
            else if (Tabs.SelectedItem == OrdersTab) await LoadOrders();
            else if (Tabs.SelectedItem == AdminTab) await LoadAdmin();
        });
    }

    private async void AddCart_Click(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        var product = Selected<Product>(CatalogList);
        int? quantity = AskQuantity(product.Name, 1, product.Stock);
        if (quantity is null) return;
        await api.Change(HttpMethod.Post, $"cart/{product.Id}/add", new { quantity });
        Success("Товар добавлен в корзину.");
    });

    private async void Favorite_Click(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        await api.Change(HttpMethod.Put, $"favorites/{Selected<Product>(CatalogList).Id}");
        Success("Товар добавлен в избранное.");
    });

    private async void Review_Click(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        var product = Selected<Product>(CatalogList);
        var dialog = new FormDialog(this, "Отзыв о товаре", "Опубликовать");
        var ownReview = (Reviews.ItemsSource as Review[])?.FirstOrDefault(r => r.Login == profile?.Login);
        var ratings = new[] { new Choice("1", "1"), new Choice("2", "2"), new Choice("3", "3"), new Choice("4", "4"), new Choice("5", "5") };
        var rating = dialog.Select("Оценка", ratings, nameof(Choice.Label), (ownReview?.Rating ?? 5) - 1);
        var comment = dialog.Text("Отзыв", ownReview?.Comment ?? "", multiline: true);
        if (dialog.ShowDialog() != true) return;
        await api.Change(HttpMethod.Put, $"products/{product.Id}/review", new { rating = rating.SelectedIndex + 1, comment = comment.Text });
        await LoadCatalog(product.Id);
        Success("Отзыв сохранён.");
    });

    private async void DeleteReview_Click(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        var review = Selected<Review>(Reviews);
        var result = MessageBox.Show(this, $"Удалить отзыв пользователя {review.Login}?", "Модерация", MessageBoxButton.YesNo);
        if (result != MessageBoxResult.Yes) return;
        await api.Change(HttpMethod.Delete, $"admin/reviews/{review.Id}");
        await LoadCatalog(Selected<Product>(CatalogList).Id);
        Success("Отзыв удалён.");
    });

    private async Task LoadCart()
    {
        var cart = await api.Get<Cart>("cart");
        CartGrid.ItemsSource = cart.Items;
        cartTotal = cart.Total;
        CartTotal.Text = $"Итого {cart.Total:N2} ₽";
    }

    private async void EditCart_Click(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        var line = Selected<CartLine>(CartGrid);
        int? quantity = AskQuantity(line.Name, line.Quantity, line.Stock);
        if (quantity is null) return;
        await api.Change(HttpMethod.Put, $"cart/{line.ProductId}", new { quantity });
        await LoadCart();
    });

    private async void RemoveCart_Click(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        await api.Change(HttpMethod.Delete, $"cart/{Selected<CartLine>(CartGrid).ProductId}");
        await LoadCart();
    });

    private async Task LoadFavorites() => FavoritesGrid.ItemsSource = await api.Get<Product[]>("favorites");

    private async void OpenFavorite_Click(object sender, RoutedEventArgs e) => await Run(() =>
        OpenCatalogProduct(Selected<Product>(FavoritesGrid).Id));

    private async Task OpenCatalogProduct(int id)
    {
        Tabs.SelectedItem = CatalogTab;
        await LoadCatalog(id, resetFilters: true);
    }

    private async void MoveFavorite_Click(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        await api.Change(HttpMethod.Post, $"favorites/{Selected<Product>(FavoritesGrid).Id}/move-to-cart");
        await LoadFavorites();
        Success("Товар перенесён в корзину.");
    });

    private async void RemoveFavorite_Click(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        await api.Change(HttpMethod.Delete, $"favorites/{Selected<Product>(FavoritesGrid).Id}");
        await LoadFavorites();
    });

    private async void Buy_Click(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        var product = Selected<Product>(CatalogList);
        int? quantity = AskQuantity(product.Name, 1, product.Stock);
        if (quantity is int count) await Checkout(product.Price * count, product.Id, count);
    });

    private async void CheckoutCart_Click(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        await LoadCart();
        if (cartTotal == 0) throw new UiError("Корзина пуста.");
        await Checkout(cartTotal);
    });

    private async Task Checkout(decimal estimate, int? productId = null, int? quantity = null)
    {
        var points = await api.Get<PickupPoint[]>("pickup-points");
        var dialog = new FormDialog(this, "Получение заказа", "Оформить");
        dialog.Note($"Итого по текущим ценам: {estimate:N2} ₽");
        var choices = new List<Choice>();
        if (points.Length > 0) choices.Add(new("Pickup", "Самовывоз из ПВЗ"));
        if (estimate > 600m) choices.Add(new("Delivery", "Доставка по адресу"));
        if (choices.Count == 0) throw new UiError("Нет доступных пунктов выдачи для этого заказа.");
        if (estimate <= 600m) dialog.Note("Доставка по адресу доступна при сумме больше 600 ₽.");
        var method = dialog.Select("Способ получения", choices, nameof(Choice.Label));
        var pickup = dialog.Select("Пункт выдачи", points, nameof(PickupPoint.Display));
        var address = dialog.Text("Адрес доставки");
        void UpdateFields()
        {
            bool usesDelivery = (method.SelectedItem as Choice)?.Value == "Delivery";
            pickup.IsEnabled = !usesDelivery;
            address.IsEnabled = usesDelivery;
        }
        method.SelectionChanged += (_, _) => UpdateFields();
        UpdateFields();
        if (dialog.ShowDialog() != true) return;
        var chosen = (Choice)method.SelectedItem;
        if (chosen.Value == "Delivery" && string.IsNullOrWhiteSpace(address.Text))
    throw new UiError("Укажите адрес доставки.");
        var order = await api.Read<Order>(HttpMethod.Post, "orders", new
        {
            productId, quantity, method = chosen.Value,
            address = chosen.Value == "Delivery" ? address.Text : null,
            pickupId = chosen.Value == "Pickup" ? (pickup.SelectedItem as PickupPoint)?.Id : null
        });
        Tabs.SelectedItem = OrdersTab;
        await LoadOrders();
        OrdersGrid.SelectedItem = (OrdersGrid.ItemsSource as Order[])?.FirstOrDefault(o => o.Id == order.Id);
        Success($"Заказ №{order.Id} оформлен.");
        ShowOrder(order);
    }

    private async Task LoadOrders()
    {
        var oldest = OrderSort.SelectedIndex == 1 ? "true" : "false";
        OrdersGrid.ItemsSource = await api.Get<Order[]>($"orders?oldestFirst={oldest}");
    }

    private async void Sort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && e.Source == OrderSort && profile is not null) await Run(LoadOrders);
    }

    private async void OrderDetails_Click(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        var order = await api.Get<Order>($"orders/{Selected<Order>(OrdersGrid).Id}");
        ShowOrder(order);
    });

    private void ShowOrder(Order order)
    {
        var dialog = new FormDialog(this, $"Заказ №{order.Id}", "", 590);
        dialog.Note($"{order.DateText} · {order.StatusText}");
        dialog.Note($"{order.MethodText} · {order.Destination}");
        foreach (var item in order.Items)
            dialog.Note($"{item.Name} · {item.Quantity} × {item.UnitPrice:N2} ₽ = {item.Amount:N2} ₽");
        dialog.Note($"Итого {order.Total:N2} ₽");
        dialog.ShowDialog();
    }

    private int? AskQuantity(string title, int current, int max)
    {
        var dialog = new FormDialog(this, title, "Продолжить");
        dialog.Note($"Доступно: {max}");
        var quantity = dialog.Text("Количество", current.ToString());
        return dialog.ShowDialog() == true ? WholeNumber(quantity.Text, 1, Math.Min(max, 10000)) : null;
    }

    private static T Selected<T>(System.Windows.Controls.Primitives.Selector selector) where T : class =>
        selector.SelectedItem as T ?? throw new UiError("Сначала выберите запись.");
    private static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    private static int WholeNumber(string text, int min, int max = int.MaxValue)
    {
        if (int.TryParse(text, out int value) && value >= min && value <= max) return value;
        throw new UiError("Введите допустимое целое количество.");
    }

    private static decimal ReadPrice(string text)
    {
        if (decimal.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var price))
            return price;
        throw new UiError("Введите корректную цену.");
    }

    private static void AddPriceFilter(string text, string key, List<string> query)
    {
        if (!string.IsNullOrWhiteSpace(text)) query.Add(key + "=" + ReadPrice(text).ToString(CultureInfo.InvariantCulture));
    }
}
