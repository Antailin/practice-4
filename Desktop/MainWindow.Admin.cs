using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;

namespace MarketplaceDesktop;

public partial class MainWindow
{
    private async void AdminTabs_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && e.Source == AdminTabs && IsAdmin) await Run(LoadAdmin);
    }

    private async Task LoadAdmin()
    {
        if (AdminTabs.SelectedItem == AdminProductsTab) AdminProducts.ItemsSource = await api.Get<Product[]>("products");
        else if (AdminTabs.SelectedItem == AdminCategoriesTab) AdminCategories.ItemsSource = await api.Get<Category[]>("categories");
        else if (AdminTabs.SelectedItem == AdminPickupTab) AdminPickup.ItemsSource = await api.Get<PickupPoint[]>("admin/pickup-points");
        else if (AdminTabs.SelectedItem == AdminOrdersTab) AdminOrders.ItemsSource = await api.Get<Order[]>("admin/orders");
    }

    private async void AddProduct_Click(object sender, RoutedEventArgs e) => await Run(() => SaveProduct(null));
    private async void EditProduct_Click(object sender, RoutedEventArgs e) => await Run(() => SaveProduct(Selected<Product>(AdminProducts)));
    private async void AdminReviews_Click(object sender, RoutedEventArgs e) => await Run(() =>
        OpenCatalogProduct(Selected<Product>(AdminProducts).Id));

    private async Task SaveProduct(Product? existing)
    {
        var categories = await api.Get<Category[]>("categories");
        var dialog = new FormDialog(this, existing is null ? "Новый товар" : "Редактирование товара");
        var name = dialog.Text("Название", existing?.Name ?? "");
        var description = dialog.Text("Описание", existing?.Description ?? "", multiline: true);
        var category = dialog.Select("Категория", categories, nameof(Category.Name),
            existing is null ? 0 : Array.FindIndex(categories, c => c.Id == existing.CategoryId));
        var price = dialog.Text("Цена, ₽", existing?.Price.ToString("0.##", CultureInfo.CurrentCulture) ?? "");
        var stock = dialog.Text("Количество на складе", existing?.Stock.ToString() ?? "0");
        var pack = dialog.Text("Штук в упаковке", existing?.PackSize.ToString() ?? "1");

        var folder = Path.Combine(AppContext.BaseDirectory, "Images");
        var images = Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder).Where(p => Path.GetExtension(p).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png")
                .Select(p => new Choice(Path.GetFileName(p), Path.GetFileName(p))).OrderBy(p => p.Value).ToArray()
            : [];
        var image = dialog.Select("Фото из папки Images", images, nameof(Choice.Label),
            existing is null ? 0 : Array.FindIndex(images, p => p.Value == existing.Image));
        var available = dialog.Flag("Доступен к покупке", existing?.Available ?? true);
        if (dialog.ShowDialog() != true) return;

        if (category.SelectedItem is not Category selectedCategory) throw new UiError("Выберите категорию.");
        if (image.SelectedItem is not Choice selectedImage) throw new UiError("Выберите фотографию.");
        var data = new
        {
            name = name.Text, description = description.Text, categoryId = selectedCategory.Id,
            price = ReadPrice(price.Text), image = selectedImage.Value, stock = WholeNumber(stock.Text, 0),
            packSize = WholeNumber(pack.Text, 1), available = available.IsChecked == true
        };
        await api.Change(existing is null ? HttpMethod.Post : HttpMethod.Put,
            existing is null ? "admin/products" : $"admin/products/{existing.Id}", data);
        await LoadAdmin();
        Success("Товар сохранён.");
    }

    private async void AddCategory_Click(object sender, RoutedEventArgs e) => await Run(() => SaveCategory(null));
    private async void EditCategory_Click(object sender, RoutedEventArgs e) => await Run(() => SaveCategory(Selected<Category>(AdminCategories)));

    private async Task SaveCategory(Category? existing)
    {
        var dialog = new FormDialog(this, existing is null ? "Новая категория" : "Редактирование категории");
        var field = dialog.Text("Название", existing?.Name ?? "");
        if (dialog.ShowDialog() != true) return;
        await api.Change(existing is null ? HttpMethod.Post : HttpMethod.Put,
            existing is null ? "admin/categories" : $"admin/categories/{existing.Id}", new { name = field.Text });
        await LoadAdmin();
        await LoadCategories();
        Success("Категория сохранена.");
    }

    private async void AddPickup_Click(object sender, RoutedEventArgs e) => await Run(() => SavePickup(null));
    private async void EditPickup_Click(object sender, RoutedEventArgs e) => await Run(() => SavePickup(Selected<PickupPoint>(AdminPickup)));

    private async Task SavePickup(PickupPoint? existing)
    {
        var dialog = new FormDialog(this, existing is null ? "Новый пункт выдачи" : "Редактирование пункта выдачи");
        var name = dialog.Text("Название", existing?.Name ?? "");
        var address = dialog.Text("Адрес", existing?.Address ?? "");
        var active = dialog.Flag("Доступен для самовывоза", existing?.Active ?? true);
        if (dialog.ShowDialog() != true) return;
        await api.Change(existing is null ? HttpMethod.Post : HttpMethod.Put,
            existing is null ? "admin/pickup-points" : $"admin/pickup-points/{existing.Id}",
            new { name = name.Text, address = address.Text, active = active.IsChecked == true });
        await LoadAdmin();
        Success("Пункт выдачи сохранён.");
    }

    private async void AdminOrderDetails_Click(object sender, RoutedEventArgs e) => await Run(async () =>
        ShowOrder(await api.Get<Order>($"admin/orders/{Selected<Order>(AdminOrders).Id}")));

    private async void ChangeOrderStatus_Click(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        var order = Selected<Order>(AdminOrders);
        var dialog = new FormDialog(this, $"Статус заказа №{order.Id}");
        var field = dialog.Select("Статус", OrderStatuses.Options, nameof(Choice.Label),
            Array.FindIndex(OrderStatuses.Options, c => c.Value == order.Status));
        if (dialog.ShowDialog() != true) return;
        await api.Change(HttpMethod.Patch, $"admin/orders/{order.Id}/status", new { status = ((Choice)field.SelectedItem).Value });
        await LoadAdmin();
        Success("Статус заказа изменён.");
    });
}
