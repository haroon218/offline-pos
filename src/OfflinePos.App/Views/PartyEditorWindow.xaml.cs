using System.Windows;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;

namespace OfflinePos.App.Views;

public partial class PartyEditorWindow : Window
{
    private readonly PartyType _type;
    private readonly Party? _existing;
    public Party? Saved { get; private set; }

    public PartyEditorWindow(PartyType type, int? partyId, string initialName = "")
    {
        InitializeComponent();
        _type = type;
        var noun = type == PartyType.Customer ? "customer" : "supplier";
        if (partyId is int id) _existing = AppHost.Parties.GetParty(id) ?? throw new BusinessException("Not found.");
        Title = _existing == null ? $"New {noun}" : $"Edit {noun}";
        Heading.Text = Title;
        if (type != PartyType.Customer) CreditPanel.Visibility = Visibility.Collapsed;

        if (_existing != null)
        {
            NameBox.Text = _existing.Name;
            PhoneBox.Text = _existing.Phone;
            AddressBox.Text = _existing.Address;
            CreditBox.Text = _existing.CreditLimit.ToString("0.##");
            ActiveCheck.IsChecked = _existing.IsActive;
            OpeningPanel.Visibility = Visibility.Collapsed;
        }
        else
        {
            NameBox.Text = initialName;
            ActiveCheck.Visibility = Visibility.Collapsed;
            OpeningLabel.Text = type == PartyType.Customer ? "OPENING BALANCE (CUSTOMER OWES YOU)" : "OPENING BALANCE (YOU OWE SUPPLIER)";
            OpeningHint.Text = "Old balance carried from before this system. Use a minus sign for an advance. Only managers can set this.";
            if (!AppHost.Session.Can(Permission.ManageParties)) OpeningPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var input = new Party
            {
                Id = _existing?.Id ?? 0,
                Type = _type,
                Name = NameBox.Text,
                Phone = PhoneBox.Text,
                Address = AddressBox.Text,
                CreditLimit = _type == PartyType.Customer ? Ui.ParseDecimal(CreditBox.Text, "Credit limit") : 0,
                IsActive = ActiveCheck.IsChecked == true
            };
            var opening = OpeningPanel.Visibility == Visibility.Visible ? Ui.ParseDecimal(OpeningBox.Text, "Opening balance") : 0;
            Saved = AppHost.Parties.SaveParty(AppHost.Session.Actor, input, opening);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            Dialogs.Exception(ex);
        }
    }
}
