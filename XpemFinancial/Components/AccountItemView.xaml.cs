using Model.DTO;

namespace XpemFinancial.Components;

public partial class AccountItemView : ContentView
{
    public AccountItemView()
    {
        InitializeComponent();
    }

    public static readonly BindableProperty CommandProperty = BindableProperty.Create(
        nameof(Command), typeof(System.Windows.Input.ICommand), typeof(AccountItemView));

    public System.Windows.Input.ICommand? Command
    {
        get => (System.Windows.Input.ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public static readonly BindableProperty CommandParameterProperty = BindableProperty.Create(
        nameof(CommandParameter), typeof(object), typeof(AccountItemView));

    public object? CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    /// <summary>
    /// Runs the command and gives a brief fade on tap, as touch feedback (a Border has no Pressed visual state).
    /// The inner Border's recognizer swallows the tap, so the command must be raised from here.
    /// </summary>
    private async void OnItemTapped(object? sender, TappedEventArgs e)
    {
        if (Command?.CanExecute(CommandParameter) == true)
            Command.Execute(CommandParameter);

        double original = ItemBorder.Opacity;
        await ItemBorder.FadeToAsync(original * 0.6, 60);
        await ItemBorder.FadeToAsync(original, 120);
    }

    public static readonly BindableProperty AccountNameProperty = BindableProperty.Create(
        nameof(AccountName), typeof(string), typeof(AccountItemView), string.Empty);

    public string AccountName
    {
        get => (string)GetValue(AccountNameProperty);
        set => SetValue(AccountNameProperty, value);
    }

    public static readonly BindableProperty BankNameProperty = BindableProperty.Create(
        nameof(BankName), typeof(string), typeof(AccountItemView), null,
        propertyChanged: (b, _, n) => ((AccountItemView)b).ShowBank(n as string));

    public string? BankName
    {
        get => (string?)GetValue(BankNameProperty);
        set => SetValue(BankNameProperty, value);
    }

    private void ShowBank(string? bank)
    {
        bool hasBank = !string.IsNullOrWhiteSpace(bank);
        BankLabel.Text = hasBank ? $"{bank!.Trim()} ·" : string.Empty;
        BankLabel.IsVisible = hasBank;
    }

    public static readonly BindableProperty AccountBalanceProperty = BindableProperty.Create(
        nameof(AccountBalance), typeof(decimal), typeof(AccountItemView), 0m);

    public decimal AccountBalance
    {
        get => (decimal)GetValue(AccountBalanceProperty);
        set => SetValue(AccountBalanceProperty, value);
    }

    public static readonly BindableProperty AccountTypeProperty = BindableProperty.Create(
        nameof(AccountType), typeof(AccountType), typeof(AccountItemView), default(AccountType));

    public AccountType AccountType
    {
        get => (AccountType)GetValue(AccountTypeProperty);
        set => SetValue(AccountTypeProperty, value);
    }

    public static readonly BindableProperty IsInactiveProperty = BindableProperty.Create(
        nameof(IsInactive), typeof(bool), typeof(AccountItemView), false);

    public bool IsInactive
    {
        get => (bool)GetValue(IsInactiveProperty);
        set => SetValue(IsInactiveProperty, value);
    }
}
