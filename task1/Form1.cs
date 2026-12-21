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
        private static readonly Color Ink = Color.FromArgb(25, 43, 41);
        private static readonly Color Muted = Color.FromArgb(77, 99, 95);
        private static readonly Color Green = Color.FromArgb(19, 105, 78);
        private static readonly Color Pale = Color.FromArgb(236, 246, 240);
        private static readonly Color Canvas = Color.FromArgb(242, 246, 244);
        private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

        private readonly ShopRepository repository = new ShopRepository();
        private readonly Dictionary<string, Image> images = new Dictionary<string, Image>();
        private List<Product> products = new List<Product>();
        private List<ShopUser> clients = new List<ShopUser>();
        private readonly List<OrderLine> cart = new List<OrderLine>();
        private List<OrderLine> editedLines = new List<OrderLine>();
        private Dictionary<int, int> reserved = new Dictionary<int, int>();
        private ShopUser user;
        private Order editing;
        private Order displayedOrder;
        private int editClientId;
        private DateTime editDate;
        private bool busy;
        private bool changing;

        private Panel body;
        private TableLayoutPanel catalogPage;
        private TableLayoutPanel basketPage;
        private TableLayoutPanel ordersPage;
        private FlowLayoutPanel navigation;
        private FlowLayoutPanel filters;
        private FlowLayoutPanel buyerFields;
        private Label account;
        private Label status;
        private Button loginButton;
        private Button catalogButton;
        private Button basketButton;
        private Button ordersButton;
        private Button addButton;
        private Button saveButton;
        private Button editButton;
        private Button deleteButton;
        private Button removeLineButton;
        private Button setQuantityButton;
        private Button cancelEditButton;
        private TextBox search;
        private ComboBox category;
        private ComboBox sort;
        private ComboBox sizes;
        private ComboBox buyer;
        private DateTimePicker orderDate;
        private NumericUpDown addQuantity;
        private NumericUpDown lineQuantity;
        private DataGridView catalogGrid;
        private DataGridView basketGrid;
        private DataGridView ordersGrid;
        private DataGridView contentsGrid;
        private PictureBox photo;
        private Label productName;
        private Label productMeta;
        private Label productPrice;
        private Label productDetails;
        private Label catalogCount;
        private Label basketTitle;
        private Label basketTotal;
        private Label orderTitle;

        private List<OrderLine> Draft => editing == null ? cart : editedLines;

        public Form1()
        {
            InitializeComponent();
            BuildWindow();
            UpdateAccess();
            ShowPage(catalogPage);
            Shown += async (sender, args) => await Run(RefreshCatalog);
        }

        private void BuildWindow()
        {
            var root = PageLayout(78, 58, 0, 29);
            root.BackColor = Canvas;
            var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4,
                Margin = Padding.Empty, Padding = new Padding(21, 8, 21, 8), BackColor = Color.White };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
            var logo = new PictureBox { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 10, 2),
                Image = LoadImage("logo.png"), SizeMode = PictureBoxSizeMode.Zoom };
            string iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "logo.ico");
            if (File.Exists(iconPath))
                Icon = new Icon(iconPath);
            account = Caption("Гость", 10, Muted);
            account.TextAlign = ContentAlignment.MiddleRight;
            account.Margin = new Padding(0, 0, 12, 0);
            loginButton = ActionButton("Войти", true, 94);
            loginButton.Anchor = AnchorStyles.Right;
            loginButton.Click += async (sender, args) => await ToggleLogin();
            header.Controls.Add(logo, 0, 0);
            header.Controls.Add(Caption("Чудо Обувь", 22, Ink, true), 1, 0);
            header.Controls.Add(account, 2, 0);
            header.Controls.Add(loginButton, 3, 0);

            navigation = Bar();
            navigation.Padding = new Padding(19, 8, 18, 3);
            catalogButton = ActionButton("Каталог", false, 110);
            basketButton = ActionButton("Корзина", false, 130);
            ordersButton = ActionButton("Заказы", false, 105);
            var refresh = ActionButton("Обновить", false, 105);
            catalogButton.Click += (sender, args) => ShowPage(catalogPage);
            basketButton.Click += async (sender, args) => await OpenBasket();
            ordersButton.Click += async (sender, args) => await Run(async () =>
            {
                ShowPage(ordersPage);
                await RefreshOrders();
            });
            refresh.Click += async (sender, args) => await Run(async () =>
            {
                await RefreshCatalog();
                if (ordersPage.Visible)
                    await RefreshOrders();
            });
            navigation.Controls.AddRange(new Control[] { catalogButton, basketButton, ordersButton, refresh });

            body = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(21, 0, 21, 8) };
            catalogPage = BuildCatalog();
            basketPage = BuildBasket();
            ordersPage = BuildOrders();
            body.Controls.AddRange(new Control[] { catalogPage, basketPage, ordersPage });
            status = Caption("Подключение к базе данных…", 9, Muted);
            status.Padding = new Padding(23, 0, 10, 0);
            root.Controls.Add(header, 0, 0);
            root.Controls.Add(navigation, 0, 1);
            root.Controls.Add(body, 0, 2);
            root.Controls.Add(status, 0, 3);
            Controls.Add(root);
        }

        private TableLayoutPanel BuildCatalog()
        {
            var page = PageLayout(39, 43, 0);
            catalogCount = Caption("Каталог", 16, Ink, true);
            page.Controls.Add(catalogCount, 0, 0);
            filters = Bar();
            search = new TextBox { Width = 205, Margin = new Padding(0, 6, 12, 2), AccessibleName = "Поиск" };
            category = DropDown(164, "Категория");
            category.Items.Add("Все категории");
            category.SelectedIndex = 0;
            sort = DropDown(180, "Сортировка");
            sort.Items.AddRange(new object[] { "По умолчанию", "Цена по возрастанию",
                "Цена по убыванию", "По наименованию" });
            sort.SelectedIndex = 0;
            filters.Controls.AddRange(new Control[] { Field("Поиск"), search, category, sort });
            search.TextChanged += (sender, args) => RenderCatalog();
            category.SelectedIndexChanged += (sender, args) => RenderCatalog();
            sort.SelectedIndexChanged += (sender, args) => RenderCatalog();
            page.Controls.Add(filters, 0, 1);

            var columns = PageLayout(0);
            columns.ColumnCount = 2;
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
            catalogGrid = Grid(67);
            catalogGrid.Columns.Add(new DataGridViewImageColumn
            {
                HeaderText = "Фото", Width = 91, ImageLayout = DataGridViewImageCellLayout.Zoom
            });
            Column(catalogGrid, "Модель", 150, 100);
            Column(catalogGrid, "Категория", 104);
            Column(catalogGrid, "Цена", 98, 0, true);
            Column(catalogGrid, "В наличии", 75, 0, true);
            catalogGrid.SelectionChanged += (sender, args) =>
            {
                if (!changing)
                    ShowProduct();
            };
            columns.Controls.Add(catalogGrid, 0, 0);

            var detail = PageLayout(39, 29, 128, 34, 0, 39, 42);
            detail.Margin = new Padding(12, 0, 0, 0);
            detail.Padding = new Padding(13, 9, 13, 8);
            detail.BackColor = Color.White;
            productName = Caption("", 11, Ink, true);
            productMeta = Caption("", 9, Muted);
            photo = new PictureBox { Dock = DockStyle.Fill, Margin = new Padding(0, 3, 0, 4),
                SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
            productPrice = Caption("", 15, Green, true);
            var detailsScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = Padding.Empty };
            productDetails = Caption("", 9, Ink);
            productDetails.AutoSize = true;
            productDetails.Dock = DockStyle.Top;
            productDetails.TextAlign = ContentAlignment.TopLeft;
            detailsScroll.Controls.Add(productDetails);
            detailsScroll.Resize += (sender, args) =>
                productDetails.MaximumSize = new Size(Math.Max(60, detailsScroll.ClientSize.Width - 18), 0);
            var choice = Bar();
            sizes = DropDown(145, "Размер");
            sizes.SelectedIndexChanged += (sender, args) => UpdateQuantity();
            addQuantity = Quantity("Количество пар");
            choice.Controls.AddRange(new Control[] { Field("Размер"), sizes, addQuantity });
            addButton = ActionButton("В корзину", true, 148);
            addButton.Dock = DockStyle.Left;
            addButton.Click += (sender, args) => AddToDraft();
            detail.Controls.Add(productName, 0, 0);
            detail.Controls.Add(productMeta, 0, 1);
            detail.Controls.Add(photo, 0, 2);
            detail.Controls.Add(productPrice, 0, 3);
            detail.Controls.Add(detailsScroll, 0, 4);
            detail.Controls.Add(choice, 0, 5);
            detail.Controls.Add(addButton, 0, 6);
            columns.Controls.Add(detail, 1, 0);
            page.Controls.Add(columns, 0, 2);
            return page;
        }

        private TableLayoutPanel BuildBasket()
        {
            var page = PageLayout(43, 43, 0, 43, 47);
            basketTitle = Caption("Корзина", 16, Ink, true);
            page.Controls.Add(basketTitle, 0, 0);
            buyerFields = Bar();
            buyer = DropDown(270, "Клиент");
            orderDate = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 111,
                Margin = new Padding(0, 6, 10, 0), AccessibleName = "Дата заказа" };
            buyer.SelectedIndexChanged += (sender, args) =>
            {
                if (!changing && buyer.SelectedItem is ShopUser selected)
                    editClientId = selected.Id;
            };
            orderDate.ValueChanged += (sender, args) =>
            {
                if (!changing)
                    editDate = orderDate.Value.Date;
            };
            buyerFields.Controls.AddRange(new Control[] { Field("Клиент"), buyer, Field("Дата"), orderDate });
            page.Controls.Add(buyerFields, 0, 1);
            basketGrid = LineGrid();
            basketGrid.SelectionChanged += (sender, args) => UpdateLineControls();
            page.Controls.Add(basketGrid, 0, 2);

            var actions = Bar();
            lineQuantity = Quantity("Количество пар");
            setQuantityButton = ActionButton("Изменить количество", false, 175);
            removeLineButton = ActionButton("Удалить позицию", false, 138);
            setQuantityButton.Click += (sender, args) => UpdateLine(false);
            removeLineButton.Click += (sender, args) => UpdateLine(true);
            actions.Controls.AddRange(new Control[] { lineQuantity, setQuantityButton, removeLineButton });
            page.Controls.Add(actions, 0, 3);
            var summary = Bar();
            basketTotal = Caption("", 12, Ink, true);
            basketTotal.AutoSize = true;
            basketTotal.Margin = new Padding(0, 9, 18, 0);
            saveButton = ActionButton("Оформить заказ", true, 155);
            saveButton.Click += async (sender, args) => await SaveDraft();
            cancelEditButton = ActionButton("Отменить правку", false, 143);
            cancelEditButton.Click += async (sender, args) =>
            {
                StopEditing();
                await Run(async () => { ShowPage(ordersPage); await RefreshOrders(); });
            };
            summary.Controls.AddRange(new Control[] { basketTotal, saveButton, cancelEditButton });
            page.Controls.Add(summary, 0, 4);
            return page;
        }

        private TableLayoutPanel BuildOrders()
        {
            var page = PageLayout(40, 45, 0, 35, 0);
            page.Controls.Add(Caption("Заказы", 16, Ink, true), 0, 0);
            var actions = Bar();
            var newOrder = ActionButton("Новый заказ", true, 126);
            editButton = ActionButton("Редактировать", false, 130);
            deleteButton = ActionButton("Удалить заказ", false, 127);
            newOrder.Click += (sender, args) => { StopEditing(); ShowPage(catalogPage); };
            editButton.Click += async (sender, args) => await StartEditing();
            deleteButton.Click += async (sender, args) => await DeleteOrder();
            actions.Controls.AddRange(new Control[] { newOrder, editButton, deleteButton });
            page.Controls.Add(actions, 0, 1);
            ordersGrid = Grid(33);
            Column(ordersGrid, "№ заказа", 91);
            Column(ordersGrid, "Дата заказа", 123);
            Column(ordersGrid, "Клиент", 165, 100);
            Column(ordersGrid, "Пар", 70, 0, true);
            Column(ordersGrid, "Сумма", 130, 0, true);
            ordersGrid.CellClick += async (sender, args) =>
            {
                if (args.RowIndex >= 0 && Selected<Order>(ordersGrid) != displayedOrder)
                    await Run(RefreshOrderLines);
            };
            ordersGrid.KeyUp += async (sender, args) =>
            {
                if (Selected<Order>(ordersGrid) != displayedOrder)
                    await Run(RefreshOrderLines);
            };
            page.Controls.Add(ordersGrid, 0, 2);
            orderTitle = Caption("Состав заказа", 12, Ink, true);
            page.Controls.Add(orderTitle, 0, 3);
            contentsGrid = LineGrid();
            page.Controls.Add(contentsGrid, 0, 4);
            return page;
        }

    }
}
