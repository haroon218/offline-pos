using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;

namespace OfflinePos.App.ViewModels;

public sealed partial class UsersViewModel : ViewModelBase
{
    [ObservableProperty] private User? _selected;
    public ObservableCollection<User> Users { get; } = new();

    public static string RoleHelp =>
        "Admin: everything, including users, settings, discount override and backups.\n" +
        "Manager: items, purchases, stock, suppliers, expenses, accounts and all reports.\n" +
        "Cashier: point of sale, customers, receiving payments and own shift only.";

    public override void OnActivated() => Load();

    [RelayCommand]
    private void Load() => Try(() =>
    {
        Users.Clear();
        foreach (var u in AppHost.Users.GetUsers()) Users.Add(u);
    });

    [RelayCommand] private void New() => Edit(null);

    [RelayCommand]
    private void EditUser(User? u)
    {
        u ??= Selected;
        if (u != null) Edit(u);
    }

    private void Edit(User? u)
    {
        var f = new FormWindow(u == null ? "New user" : $"Edit {u.Username}", RoleHelp, 480);
        var username = f.Text("Username", u?.Username ?? "", 40);
        var fullName = f.Text("Full name", u?.FullName ?? "", 80);
        var role = f.Combo("Role", new[] { Role.Cashier, Role.Manager, Role.Admin }, r => r.ToString(), u?.Role ?? Role.Cashier);
        var pwd = f.Password(u == null ? "Password" : "New password (leave empty to keep)");
        var active = u == null ? null : f.Check("Active (can sign in)", u.IsActive);
        if (u != null) f.Note("If you set a new password the user must change it at next sign-in.");
        if (f.Show(() =>
            {
                if (u != null && u.Id == Session.User?.Id && active?.IsChecked != true)
                    throw new BusinessException("You cannot deactivate your own account.");
                AppHost.Users.SaveUser(Session.Actor, new User
                {
                    Id = u?.Id ?? 0, Username = username.Text, FullName = fullName.Text,
                    Role = FormWindow.Selected<Role>(role), IsActive = active?.IsChecked ?? true, MustChangePassword = true
                }, string.IsNullOrEmpty(pwd.Password) ? null : pwd.Password);
            }))
            Load();
    }
}
