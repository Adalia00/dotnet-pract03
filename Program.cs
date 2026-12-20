using System.Globalization;

// === Інтерфейс: усе, що має назву й ціну ===
interface IPriced
{
    string Name { get; }
    decimal Price { get; }
}

// === Товар ===
class Product : IPriced
{
    private string _name = string.Empty;
    private decimal _price;

    public string Name
    {
        get => _name;
        set => _name = string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException("Назва товару не може бути порожньою.", nameof(value))
            : value.Trim();
    }

    public decimal Price
    {
        get => _price;
        set => _price = value > 0
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), "Ціна має бути додатною.");
    }

    public Product(string name, decimal price)
    {
        Name = name;
        Price = price;
    }
}

// === Дані події: стара й нова сума кошика ===
class TotalChangedEventArgs : EventArgs
{
    public decimal OldTotal { get; }
    public decimal NewTotal { get; }

    public TotalChangedEventArgs(decimal oldTotal, decimal newTotal)
    {
        OldTotal = oldTotal;
        NewTotal = newTotal;
    }
}

// === Узагальнений кошик з обмеженням типу: T має реалізовувати IPriced ===
class Cart<T> where T : IPriced
{
    private readonly List<T> _items = new();

    // Необов'язкове правило: null — знижку не задано, сума не змінюється
    private Func<decimal, decimal>? _discount;

    public event EventHandler<TotalChangedEventArgs>? TotalChanged;

    public int Count => _items.Count;

    public void Add(T item)
    {
        decimal oldTotal = GetTotal(); // стара сума — до зміни
        _items.Add(item);
        OnTotalChanged(new TotalChangedEventArgs(oldTotal, GetTotal())); // подія — після зміни
    }

    public bool Remove(string name)
    {
        int index = _items.FindIndex(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));

        if (index < 0)
        {
            return false;
        }

        decimal oldTotal = GetTotal();
        _items.RemoveAt(index);
        OnTotalChanged(new TotalChangedEventArgs(oldTotal, GetTotal()));
        return true;
    }

    // Сума товарів без урахування знижки
    public decimal GetSubtotal()
    {
        decimal sum = 0;

        foreach (T item in _items)
        {
            sum += item.Price;
        }

        return sum;
    }

    // Сума до сплати: знижка (якщо задана) застосовується до суми товарів
    public decimal GetTotal()
    {
        decimal subtotal = GetSubtotal();
        return _discount?.Invoke(subtotal) ?? subtotal;
    }

    public void ForEach(Action<T> action)
    {
        foreach (T item in _items)
        {
            action(item);
        }
    }

    public void SetDiscount(Func<decimal, decimal>? discount)
    {
        decimal oldTotal = GetTotal();
        _discount = discount;
        OnTotalChanged(new TotalChangedEventArgs(oldTotal, GetTotal()));
    }

    protected virtual void OnTotalChanged(TotalChangedEventArgs e) => TotalChanged?.Invoke(this, e);
}

class Program
{
    // Поріг безкоштовної доставки, грн
    const decimal FreeDeliveryThreshold = 1000m;

    // Промокод, який зараз діє (лише для відображення; саму знижку зберігає кошик)
    static string? _activePromo;

    // Правила знижок: новий промокод — це ще один рядок у словнику, клас Cart<T> не змінюється
    static readonly Dictionary<string, Func<decimal, decimal>> PromoCodes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["SALE10"] = total => total * 0.9m,
            ["MINUS100"] = total => Math.Max(total - 100, 0),
            ["BIG20"] = total => total >= 2000 ? total * 0.8m : total,
        };

    static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.InputEncoding = System.Text.Encoding.UTF8;

        // === 1. Кошик, заповнений наперед у коді ===
        var cart = new Cart<Product>();
        cart.Add(new Product("Навушники", 800m));
        cart.Add(new Product("Кабель", 150m));

        // === 2. Підписники на подію (після початкового заповнення, щоб не засмічувати вивід) ===
        // Підписник 1 — іменований метод: виводить нову суму (без переходу на новий рядок)
        cart.TotalChanged += PrintTotal;

        // Підписник 2 — лямбда: доповнює рядок повідомленням про доставку.
        // Обробники викликаються в порядку підписки, тому обидва повідомлення стоять в одному рядку.
        cart.TotalChanged += (sender, e) =>
        {
            if (e.NewTotal >= FreeDeliveryThreshold)
            {
                Console.WriteLine("Доставка безкоштовна!");
            }
            else
            {
                Console.WriteLine($"До безкоштовної доставки: {FormatMoney(FreeDeliveryThreshold - e.NewTotal)}");
            }
        };

        // === 3. Головний цикл меню ===
        bool isRunning = true;

        while (isRunning)
        {
            Console.WriteLine("\n=== Кошик інтернет-магазину ===");
            Console.WriteLine("1. Вихід");
            Console.WriteLine("2. Додати товар");
            Console.WriteLine("3. Прибрати товар");
            Console.WriteLine("4. Показати кошик");
            Console.WriteLine("5. Ввести промокод");
            Console.WriteLine("6. Скасувати промокод");
            Console.WriteLine("7. Промокод з власним відсотком");

            int choice = ReadInt("Ваш вибір: ", 1, 7);

            isRunning = choice switch
            {
                1 => false,
                2 => HandleAdd(cart),
                3 => HandleRemove(cart),
                4 => HandleShow(cart),
                5 => HandlePromo(cart),
                6 => HandleCancelPromo(cart),
                7 => HandleCustomPercent(cart),
                _ => true // недосяжно: ReadInt уже обмежив ввід діапазоном 1-7
            };
        }

        Console.WriteLine("Роботу завершено.");
    }

    // === 4. Обробник події — іменований метод ===

    static void PrintTotal(object? sender, TotalChangedEventArgs e)
    {
        Console.Write($"Сума: {FormatMoney(e.NewTotal)}. ");
    }

    // === 5. Обробники пунктів меню (повертають true — цикл триває) ===

    static bool HandleAdd(Cart<Product> cart)
    {
        string name = ReadNonEmpty("Назва товару: ");
        decimal price = ReadDecimal("Ціна, грн: ");

        Console.WriteLine($"> Додано: {name}, {FormatMoney(price)}");
        cart.Add(new Product(name, price)); // спричиняє подію TotalChanged
        return true;
    }

    static bool HandleRemove(Cart<Product> cart)
    {
        if (cart.Count == 0)
        {
            Console.WriteLine("Кошик порожній.");
            return true;
        }

        string name = ReadNonEmpty("Назва товару для видалення: ");

        if (cart.Remove(name))
        {
            // Повідомлення про нову суму вже виведено підписниками події
        }
        else
        {
            Console.WriteLine($"Товар «{name}» у кошику не знайдено.");
        }

        return true;
    }

    static bool HandleShow(Cart<Product> cart)
    {
        if (cart.Count == 0)
        {
            Console.WriteLine("Кошик порожній.");
            return true;
        }

        Console.WriteLine("\n--- Кошик ---");

        // Action<T> — лямбда із замиканням на лічильник number
        int number = 0;
        cart.ForEach(p => Console.WriteLine($"{++number}. {p.Name} — {FormatMoney(p.Price)}"));

        decimal subtotal = cart.GetSubtotal();
        decimal total = cart.GetTotal();

        Console.WriteLine($"Сума товарів: {FormatMoney(subtotal)}");

        if (_activePromo is not null)
        {
            Console.WriteLine($"Промокод {_activePromo}: {FormatMoney(total - subtotal)}");
        }

        Console.WriteLine($"Сума до сплати: {FormatMoney(total)}");

        Console.WriteLine(total >= FreeDeliveryThreshold
            ? "Доставка безкоштовна!"
            : $"До безкоштовної доставки: {FormatMoney(FreeDeliveryThreshold - total)}");

        return true;
    }

    static bool HandlePromo(Cart<Product> cart)
    {
        string code = ReadNonEmpty("Промокод: ").ToUpper();

        if (PromoCodes.TryGetValue(code, out Func<decimal, decimal>? rule))
        {
            _activePromo = code;
            cart.SetDiscount(rule);
            Console.WriteLine($"Промокод {code} застосовано.");
        }
        else
        {
            Console.WriteLine($"Невідомий промокод: {code}.");
        }

        return true;
    }

    static bool HandleCancelPromo(Cart<Product> cart)
    {
        _activePromo = null;
        cart.SetDiscount(null); // повернення до поведінки за замовчуванням
        Console.WriteLine("Промокод скасовано.");
        return true;
    }

    // Додатково: лямбда захоплює введений відсоток (замикання)
    static bool HandleCustomPercent(Cart<Product> cart)
    {
        decimal percent = ReadDecimal("Відсоток знижки (1-99): ", max: 99m);

        _activePromo = $"-{percent}%";
        cart.SetDiscount(total => total * (100 - percent) / 100);
        Console.WriteLine($"Знижку {percent}% застосовано.");
        return true;
    }

    // === 6. Допоміжні методи ===

    static string FormatMoney(decimal value) => $"{value:F2} грн";

    static string ReadNonEmpty(string prompt)
    {
        while (true)
        {
            Console.Write(prompt);
            string? input = Console.ReadLine();

            if (!string.IsNullOrWhiteSpace(input))
            {
                return input.Trim();
            }

            Console.WriteLine("Значення не може бути порожнім.");
        }
    }

    // Додатне число; приймає і крапку, і кому як десятковий роздільник
    static decimal ReadDecimal(string prompt, decimal max = decimal.MaxValue)
    {
        while (true)
        {
            Console.Write(prompt);
            string? input = Console.ReadLine()?.Trim().Replace(',', '.');

            if (decimal.TryParse(input, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value)
                && value > 0 && value <= max)
            {
                return value;
            }

            Console.WriteLine(max == decimal.MaxValue
                ? "Некоректне значення. Введіть додатне число (наприклад, 199.90)."
                : $"Некоректне значення. Введіть число від 0 (не включно) до {max}.");
        }
    }

    static int ReadInt(string prompt, int min = int.MinValue, int max = int.MaxValue)
    {
        while (true)
        {
            Console.Write(prompt);
            string? input = Console.ReadLine();

            if (int.TryParse(input, out int value) && value >= min && value <= max)
            {
                return value;
            }

            Console.WriteLine($"Некоректне значення. Введіть ціле число від {min} до {max}.");
        }
    }
}