using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using MySqlConnector;

namespace task1
{
    public partial class Form1 : Form
    {
        private async Task Run(Func<Task> action)
        {
            if (busy)
                return;
            busy = true;
            UseWaitCursor = true;
            navigation.Enabled = false;
            loginButton.Enabled = false;
            body.Enabled = false;
            try
            {
                await action();
            }
            catch (MySqlException error)
            {
                status.Text = error.Number == 1049
                    ? "Схема базы данных не найдена. Требуется импорт данных."
                    : error.Number == 1044 || error.Number == 1045
                        ? "MySQL отклонил доступ. Проверьте права и настройки подключения."
                        : error.Number == 0 || error.Number == 1042 || error.Number == 2003 || error.Number == 2013
                            ? "MySQL не отвечает. Проверьте подключение и нажмите «Обновить»."
                            : "Ошибка MySQL. " + error.Message;
            }
            catch (InvalidOperationException error)
            {
                status.Text = error.Message;
            }
            finally
            {
                busy = false;
                if (!IsDisposed && !Disposing)
                {
                    body.Enabled = true;
                    navigation.Enabled = true;
                    loginButton.Enabled = true;
                    UseWaitCursor = false;
                }
            }
        }

        private async Task RefreshCatalog()
        {
            status.Text = "Загружаем каталог…";
            products = await Task.Run(repository.LoadCatalog);
            if (IsDisposed)
                return;
            changing = true;
            var selected = category.SelectedItem as string;
            category.Items.Clear();
            category.Items.Add("Все категории");
            category.Items.AddRange(products.Select(p => p.Category).Distinct().OrderBy(x => x)
                .Cast<object>().ToArray());
            category.SelectedItem = selected;
            if (category.SelectedIndex == -1)
                category.SelectedIndex = 0;
            changing = false;
            RenderCatalog();
            status.Text = "Каталог обновлён";
        }

        private void RenderCatalog()
        {
            if (changing)
                return;
            int id = Selected<Product>(catalogGrid)?.Id ?? 0;
            IEnumerable<Product> list = products;
            if (user != null)
            {
                if (category.SelectedIndex > 0)
                    list = list.Where(p => p.Category == (string)category.SelectedItem);
                string term = search.Text.Trim();
                if (term.Length > 0)
                    list = list.Where(p => Contains(p.Name, term) || Contains(p.Maker, term) ||
                        Contains(p.Category, term) || Contains(p.Subcategory, term));
                switch (sort.SelectedIndex)
                {
                    case 1: list = list.OrderBy(p => p.Price).ThenBy(p => p.Name); break;
                    case 2: list = list.OrderByDescending(p => p.Price).ThenBy(p => p.Name); break;
                    case 3: list = list.OrderBy(p => p.Name); break;
                }
            }

            changing = true;
            catalogGrid.Rows.Clear();
            DataGridViewRow match = null;
            foreach (var product in list)
            {
                int row = catalogGrid.Rows.Add(LoadImage(Path.Combine("Products", Path.GetFileName(product.Picture))) ??
                    LoadImage("placeholder.png"), product.Name, product.Category, Money(product.Price),
                    product.Sizes.Sum(s => s.Available));
                catalogGrid.Rows[row].Tag = product;
                if (product.Id == id)
                    match = catalogGrid.Rows[row];
            }
            SelectRow(catalogGrid, match, 1);
            catalogCount.Text = catalogGrid.Rows.Count == 0 ? "Каталог"
                : "Каталог  ·  " + catalogGrid.Rows.Count + " моделей";
            changing = false;
            ShowProduct();
        }

        private void ShowProduct()
        {
            var product = Selected<Product>(catalogGrid);
            productName.Text = product?.Name ?? "Модели не найдены";
            productMeta.Text = product == null ? "" : product.Subcategory + "  ·  " + product.Maker;
            productPrice.Text = product == null ? "" : Money(product.Price);
            photo.Image = product == null ? null : LoadImage(Path.Combine("Products", Path.GetFileName(product.Picture))) ??
                LoadImage("placeholder.png");
            productDetails.Text = product == null ? "" : product.Description + "\r\n\r\nСостав\r\n" + product.Materials;
            int previous = (sizes.SelectedItem as SizeChoice)?.Item.Id ?? 0;
            sizes.Items.Clear();
            if (product != null)
            {
                foreach (var size in product.Sizes.Where(s => Capacity(s) > 0))
                    sizes.Items.Add(new SizeChoice { Item = size, Available = Capacity(size) });
            }
            var choice = sizes.Items.Cast<SizeChoice>().FirstOrDefault(s => s.Item.Id == previous);
            if (choice != null)
                sizes.SelectedItem = choice;
            else if (sizes.Items.Count > 0)
                sizes.SelectedIndex = 0;
            UpdateQuantity();
        }

        private int Capacity(StockItem stock)
        {
            return stock.Available + (reserved.TryGetValue(stock.Id, out int original) ? original : 0);
        }

        private void UpdateQuantity()
        {
            var size = sizes.SelectedItem as SizeChoice;
            int inDraft = size == null ? 0 : Draft.FirstOrDefault(l => l.StockId == size.Item.Id)?.Quantity ?? 0;
            int remaining = size == null ? 0 : size.Available - inDraft;
            addQuantity.Maximum = Math.Max(1, remaining);
            addQuantity.Enabled = user != null && remaining > 0;
            addButton.Enabled = user != null && remaining > 0;
        }

        private void AddToDraft()
        {
            if (user == null || !(sizes.SelectedItem is SizeChoice size))
                return;
            int quantity = (int)addQuantity.Value;
            var line = Draft.FirstOrDefault(l => l.StockId == size.Item.Id);
            if ((line?.Quantity ?? 0) + quantity > size.Available)
                return;
            if (line == null)
                Draft.Add(new OrderLine { StockId = size.Item.Id, Name = size.Item.Product.Name,
                    Size = size.Item.Size, Price = size.Item.Product.Price, Quantity = quantity });
            else
                line.Quantity += quantity;
            addQuantity.Value = 1;
            UpdateQuantity();
            UpdateBasketButton();
            status.Text = size.Item.Product.Name + " добавлен в " + (editing == null ? "корзину" : "заказ");
        }

        private async Task ToggleLogin()
        {
            if (user != null)
            {
                user = null;
                cart.Clear();
                StopEditing();
                clients.Clear();
                editClientId = 0;
                UpdateAccess();
                RenderCatalog();
                ShowPage(catalogPage);
                status.Text = "Гостевой доступ";
                return;
            }

            using (var dialog = new Form { Text = "Вход", StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                ShowInTaskbar = false, ClientSize = new Size(320, 143), Font = Font, BackColor = Canvas })
            {
                var layout = PageLayout(28, 35, 0);
                layout.Padding = new Padding(16, 11, 16, 10);
                var input = new TextBox { Dock = DockStyle.Top, MaxLength = 50, AccessibleName = "Логин" };
                var submit = ActionButton("Войти", true, 94);
                submit.DialogResult = DialogResult.OK;
                submit.Enabled = false;
                input.TextChanged += (sender, args) => submit.Enabled = input.Text.Trim().Length > 0;
                var cancel = ActionButton("Отмена", false, 93);
                cancel.DialogResult = DialogResult.Cancel;
                var buttons = Bar();
                buttons.Controls.AddRange(new Control[] { submit, cancel });
                dialog.AcceptButton = submit;
                dialog.CancelButton = cancel;
                dialog.ActiveControl = input;
                layout.Controls.Add(Caption("Логин", 10, Ink, true), 0, 0);
                layout.Controls.Add(input, 0, 1);
                layout.Controls.Add(buttons, 0, 2);
                dialog.Controls.Add(layout);
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                await Run(async () =>
                {
                    string login = input.Text;
                    var found = await Task.Run(() => repository.FindUser(login));
                    if (found == null)
                    {
                        status.Text = "Пользователь не найден. Проверьте логин.";
                        MessageBox.Show(this, status.Text, "Вход", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    user = found;
                    editClientId = user.Id;
                    UpdateAccess();
                    RenderCatalog();
                    if (products.Count == 0)
                        await RefreshCatalog();
                    status.Text = "Выполнен вход";
                });
            }
        }

        private async Task OpenBasket()
        {
            if (user == null)
                return;
            await Run(async () =>
            {
                if (user.CanManage && clients.Count == 0)
                    clients = await Task.Run(repository.LoadClients);
                RenderBasket();
                ShowPage(basketPage);
            });
        }

        private void RenderBasket(int stockId = 0)
        {
            changing = true;
            basketTitle.Text = editing == null ? "Корзина" : "Редактирование заказа № " + editing.Id;
            buyerFields.Visible = user.CanManage;
            basketPage.RowStyles[1].Height = user.CanManage ? 43 : 0;
            orderDate.Enabled = editing != null;
            if (user.CanManage)
            {
                buyer.Items.Clear();
                buyer.Items.AddRange(clients.Cast<object>().ToArray());
                buyer.SelectedItem = clients.FirstOrDefault(c => c.Id == editClientId)
                    ?? clients.FirstOrDefault(c => c.Id == user.Id);
                orderDate.Value = editing == null ? DateTime.Today : editDate;
            }
            PopulateLines(basketGrid, Draft, stockId);
            saveButton.Text = editing == null ? "Оформить заказ" : "Сохранить заказ";
            saveButton.Enabled = Draft.Count > 0;
            cancelEditButton.Visible = editing != null;
            basketTotal.Text = "Итого  " + Money(Draft.Sum(l => l.Total)) + "   ·   Пар  " + Draft.Sum(l => l.Quantity);
            changing = false;
            UpdateLineControls();
            UpdateBasketButton();
        }

        private void UpdateLineControls()
        {
            if (changing)
                return;
            var line = Selected<OrderLine>(basketGrid);
            var stock = line == null ? null : products.SelectMany(p => p.Sizes).FirstOrDefault(s => s.Id == line.StockId);
            int maximum = stock == null ? 0 : Capacity(stock);
            setQuantityButton.Enabled = line != null && maximum > 0;
            lineQuantity.Enabled = setQuantityButton.Enabled;
            removeLineButton.Enabled = line != null;
            lineQuantity.Maximum = Math.Max(line?.Quantity ?? 1, Math.Max(1, maximum));
            lineQuantity.Value = line?.Quantity ?? 1;
        }

        private void UpdateLine(bool delete)
        {
            var line = Selected<OrderLine>(basketGrid);
            if (line == null)
                return;
            if (delete)
                Draft.Remove(line);
            else
            {
                var stock = products.SelectMany(p => p.Sizes).FirstOrDefault(s => s.Id == line.StockId);
                if (stock == null || lineQuantity.Value > Capacity(stock))
                {
                    status.Text = "Выбранное количество превышает остаток.";
                    return;
                }
                line.Quantity = (int)lineQuantity.Value;
            }
            RenderBasket(line.StockId);
            UpdateQuantity();
        }

        private async Task SaveDraft()
        {
            if (user == null || Draft.Count == 0)
                return;
            await Run(async () =>
            {
                bool wasEditing = editing != null;
                var actor = user;
                var existing = editing;
                int clientId = actor.CanManage ? (buyer.SelectedItem as ShopUser)?.Id ?? actor.Id : actor.Id;
                DateTime date = wasEditing ? orderDate.Value.Date : DateTime.Today;
                var lines = Draft.ToList();
                int id = await Task.Run(() => repository.SaveOrder(actor, existing, clientId, date, lines));
                if (!wasEditing)
                    cart.Clear();
                StopEditing();
                editClientId = user.Id;
                RenderBasket();
                ShowPage(actor.CanManage ? ordersPage : catalogPage);
                await RefreshCatalog();
                if (actor.CanManage)
                    await RefreshOrders(id);
                status.Text = "Заказ № " + id + (wasEditing ? " сохранён" : " оформлен");
            });
        }

        private async Task RefreshOrders(int selectedId = 0)
        {
            var actor = user;
            if (actor == null || !actor.CanManage)
                return;
            if (selectedId == 0)
                selectedId = Selected<Order>(ordersGrid)?.Id ?? 0;
            var orders = await Task.Run(() => repository.LoadOrders(actor));
            if (IsDisposed)
                return;
            changing = true;
            ordersGrid.Rows.Clear();
            DataGridViewRow match = null;
            foreach (var order in orders)
            {
                int row = ordersGrid.Rows.Add(order.Id, order.Date.ToString("dd.MM.yyyy"), order.Client,
                    order.Pairs, Money(order.Total));
                ordersGrid.Rows[row].Tag = order;
                if (order.Id == selectedId)
                    match = ordersGrid.Rows[row];
            }
            SelectRow(ordersGrid, match);
            changing = false;
            await RefreshOrderLines();
        }

        private async Task RefreshOrderLines()
        {
            var order = Selected<Order>(ordersGrid);
            var actor = user;
            editButton.Enabled = order != null && actor?.IsAdmin == true;
            deleteButton.Enabled = order != null && actor?.CanManage == true;
            orderTitle.Text = order == null ? "Состав заказа" : "Состав заказа № " + order.Id;
            if (order == displayedOrder)
                return;
            displayedOrder = null;
            contentsGrid.Rows.Clear();
            if (order == null || actor?.CanManage != true)
                return;
            var lines = await Task.Run(() => repository.LoadOrderLines(actor, order.Id));
            if (!IsDisposed)
            {
                PopulateLines(contentsGrid, lines);
                displayedOrder = order;
            }
        }

        private async Task StartEditing()
        {
            var order = Selected<Order>(ordersGrid);
            var actor = user;
            if (order == null || actor?.IsAdmin != true)
                return;
            await Run(async () =>
            {
                if (clients.Count == 0)
                    clients = await Task.Run(repository.LoadClients);
                await RefreshCatalog();
                var lines = await Task.Run(() => repository.LoadOrderLines(actor, order.Id));
                editing = order;
                editedLines = lines;
                reserved = lines.ToDictionary(l => l.StockId, l => l.Quantity);
                editDate = order.Date;
                editClientId = order.ClientId;
                RenderBasket();
                ShowPage(basketPage);
            });
        }

        private async Task DeleteOrder()
        {
            var order = Selected<Order>(ordersGrid);
            var actor = user;
            if (order == null || actor?.CanManage != true)
                return;
            if (MessageBox.Show(this, "Удалить заказ № " + order.Id + "? Пары вернутся в остаток.",
                "Удаление заказа", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            await Run(async () =>
            {
                await Task.Run(() => repository.DeleteOrder(actor, order));
                if (editing?.Id == order.Id)
                    StopEditing();
                await RefreshCatalog();
                await RefreshOrders();
                status.Text = "Заказ № " + order.Id + " удалён";
            });
        }

        private void StopEditing()
        {
            editing = null;
            editedLines.Clear();
            reserved.Clear();
            editClientId = user?.Id ?? 0;
            UpdateBasketButton();
        }

        private void UpdateAccess()
        {
            account.Text = user == null ? "Гость" : user.Name + "\r\n" + user.Role;
            loginButton.Text = user == null ? "Войти" : "Выйти";
            basketButton.Visible = user != null;
            ordersButton.Visible = user?.CanManage == true;
            filters.Visible = user != null;
            catalogPage.RowStyles[1].Height = user == null ? 0 : 43;
            addButton.Visible = user != null;
            addQuantity.Visible = user != null;
            editButton.Visible = user?.IsAdmin == true;
            UpdateBasketButton();
        }

        private void UpdateBasketButton()
        {
            basketButton.Text = editing == null ? "Корзина (" + cart.Sum(l => l.Quantity) + ")" : "Правка заказа";
            addButton.Text = editing == null ? "В корзину" : "Добавить в заказ";
        }

        private void ShowPage(Control page)
        {
            catalogPage.Visible = page == catalogPage;
            basketPage.Visible = page == basketPage;
            ordersPage.Visible = page == ordersPage;
            page.BringToFront();
            catalogButton.BackColor = page == catalogPage ? Pale : Color.White;
            basketButton.BackColor = page == basketPage ? Pale : Color.White;
            ordersButton.BackColor = page == ordersPage ? Pale : Color.White;
            if (page == catalogPage)
                ShowProduct();
        }

        private Image LoadImage(string relative)
        {
            if (!images.TryGetValue(relative, out Image image))
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", relative);
                if (File.Exists(path))
                    using (var original = Image.FromFile(path))
                        image = new Bitmap(original);
                images[relative] = image;
            }
            return image;
        }

        private static bool Contains(string text, string term) =>
            text.IndexOf(term, StringComparison.CurrentCultureIgnoreCase) >= 0;

        private static string Money(decimal amount) => amount.ToString("N2", Russian) + " ₽";

        private static T Selected<T>(DataGridView grid) where T : class => grid.CurrentRow?.Tag as T;

        private static void SelectRow(DataGridView grid, DataGridViewRow row, int column = 0)
        {
            if (grid.Rows.Count > 0)
                grid.CurrentCell = (row ?? grid.Rows[0]).Cells[column];
        }

        private static void PopulateLines(DataGridView grid, IEnumerable<OrderLine> lines, int stockId = 0)
        {
            grid.Rows.Clear();
            DataGridViewRow match = null;
            foreach (var line in lines)
            {
                int index = grid.Rows.Add(line.Name, line.Size.ToString("0.#", Russian), line.Quantity,
                    Money(line.Price), Money(line.Total));
                var row = grid.Rows[index];
                row.Tag = line;
                if (line.StockId == stockId)
                    match = row;
            }
            SelectRow(grid, match);
        }

        private static TableLayoutPanel PageLayout(params int[] heights)
        {
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = heights.Length,
                ColumnCount = 1, Margin = Padding.Empty };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in heights)
                panel.RowStyles.Add(height == 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, height));
            return panel;
        }

        private static FlowLayoutPanel Bar() => new FlowLayoutPanel { Dock = DockStyle.Fill,
            Margin = Padding.Empty, WrapContents = false };

        private static Label Caption(string text, float size, Color color, bool bold = false) => new Label
        {
            Text = text, Dock = DockStyle.Fill, Margin = Padding.Empty, ForeColor = color,
            Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
            TextAlign = ContentAlignment.MiddleLeft
        };

        private static Label Field(string text) => new Label { Text = text, AutoSize = true,
            ForeColor = Muted, Margin = new Padding(0, 9, 7, 0) };

        private static Button ActionButton(string text, bool primary, int width)
        {
            var button = new Button { Text = text, Width = width, Height = 34, Margin = new Padding(0, 2, 8, 2),
                FlatStyle = FlatStyle.Flat, BackColor = primary ? Green : Color.White,
                ForeColor = primary ? Color.White : Ink, Cursor = Cursors.Hand };
            button.FlatAppearance.BorderColor = primary ? Green : Color.FromArgb(202, 217, 210);
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(13, 85, 62) : Pale;
            return button;
        }

        private static ComboBox DropDown(int width, string name) => new ComboBox
        {
            Width = width, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = name,
            Margin = new Padding(0, 6, 9, 0)
        };

        private static NumericUpDown Quantity(string name) => new NumericUpDown
        {
            Minimum = 1, Maximum = 1, Value = 1, Width = 65, AccessibleName = name,
            Margin = new Padding(0, 6, 8, 0)
        };

        private static DataGridView Grid(int rowHeight)
        {
            var grid = new DataGridView
            {
                Dock = DockStyle.Fill, Margin = Padding.Empty, BackgroundColor = Color.White,
                BorderStyle = BorderStyle.None, ReadOnly = true, MultiSelect = false, RowHeadersVisible = false,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal, GridColor = Canvas,
                EnableHeadersVisualStyles = false, ColumnHeadersHeight = 34,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect
            };
            grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(228, 238, 233);
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Ink;
            grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9, FontStyle.Bold);
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = grid.ColumnHeadersDefaultCellStyle.BackColor;
            grid.DefaultCellStyle.ForeColor = Ink;
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(211, 235, 222);
            grid.DefaultCellStyle.SelectionForeColor = Ink;
            grid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            grid.DefaultCellStyle.Padding = new Padding(6, 0, 7, 0);
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(249, 252, 250);
            grid.RowTemplate.Height = rowHeight;
            return grid;
        }

        private static void Column(DataGridView grid, string header, int width, int fill = 0, bool right = false)
        {
            var column = new DataGridViewTextBoxColumn { HeaderText = header, Width = width,
                SortMode = DataGridViewColumnSortMode.NotSortable };
            if (fill > 0)
            {
                column.MinimumWidth = width;
                column.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
                column.FillWeight = fill;
            }
            if (right)
                column.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            grid.Columns.Add(column);
        }

        private static DataGridView LineGrid()
        {
            var grid = Grid(35);
            Column(grid, "Модель", 150, 100);
            Column(grid, "Размер", 77, 0, true);
            Column(grid, "Пар", 64, 0, true);
            Column(grid, "За пару", 112, 0, true);
            Column(grid, "Сумма", 118, 0, true);
            return grid;
        }

        private sealed class SizeChoice
        {
            public StockItem Item { get; set; }
            public int Available { get; set; }
            public override string ToString() => Item.Size.ToString("0.#", Russian) + "  ·  " + Available + " в наличии";
        }
    }
}
