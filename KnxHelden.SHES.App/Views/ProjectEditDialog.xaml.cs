using KnxHelden.SHES.Services.Projects;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Models.Observables;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.ApplicationModel.Resources;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace KnxHelden.SHES.App.Views;

public sealed partial class ProjectEditDialog : ContentDialog
{
    private readonly IProjectService projects = App.Services.GetRequiredService<IProjectService>();
    private readonly ResourceLoader resources = App.Services.GetRequiredService<ResourceLoader>();
    private readonly SemaphoreSlim writes = new(1, 1);
    private ObservableProject? editing;
    private bool closing;
    private readonly ItemState[] states = Enum.GetValues<ItemState>();

    public ProjectEditDialog()
    {
        InitializeComponent();
        EditState.ItemsSource = states.Select(state => resources.GetString("ProjectState_" + state)).ToArray();
    }

    internal async Task EditAsync(ObservableProject project)
    {
        if (editing != null) return;
        EditName.Text = project.Name ?? "";
        EditNumber.Text = project.Number ?? "";
        EditClientFirstName.Text = project.ClientFirstName ?? "";
        EditClientSurname.Text = project.ClientSurname ?? "";
        EditClientPhone.Text = project.ClientPhone ?? "";
        EditClientEmail.Text = project.ClientEmail ?? "";
        EditConstructionStreet.Text = project.ConstructionStreet ?? "";
        EditConstructionPostalCode.Text = project.ConstructionPostalCode ?? "";
        EditConstructionCity.Text = project.ConstructionCity ?? "";
        EditState.SelectedIndex = Array.IndexOf(states, project.State);
        SecondaryButtonText = "";
        SaveStatus.Text = "";
        editing = project;
        var maxWidth = (double)Resources["ContentDialogMaxWidth"];
        // Reserve the dialog's horizontal padding and border on both sides.
        void Resize(XamlRoot root, XamlRootChangedEventArgs? args) =>
            EditorForm.Width = Math.Clamp(root.Size.Width - 112, 0, maxWidth - 50);
        Resize(XamlRoot, null);
        XamlRoot.Changed += Resize;
        try { await ShowAsync(); }
        finally
        {
            XamlRoot.Changed -= Resize;
            editing = null;
            closing = false;
        }
    }

    private async void SaveOnLeave(object sender, RoutedEventArgs e)
    {
        if (!closing && editing != null) await SaveChanges((TextBox)sender);
    }

    private async void StateChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!closing && editing != null) await SaveChanges(EditState);
    }

    private void CloseEditor(object sender, RoutedEventArgs e) => Hide();

    private async void EditorClosing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        var deferral = args.GetDeferral();
        closing = true;
        try
        {
            if (args.Result == ContentDialogResult.Secondary)
            {
                await writes.WaitAsync();
                writes.Release();
            }
            else if (!await SaveChanges())
            {
                args.Cancel = true;
                closing = false;
            }
        }
        finally { deferral.Complete(); }
    }

    // Serialize focus changes and wait for the last write before dismissing the dialog.
    private async Task<bool> SaveChanges(Control? field = null)
    {
        await writes.WaitAsync();
        try
        {
            if (editing is not { } current) return true;
            bool changed = false;
            string Value(TextBox box, string original)
            {
                if ((field != null && field != box) || (original ?? "") == box.Text) return original!;
                changed = true;
                return box.Text;
            }

            var state = (field == null || field == EditState) && EditState.SelectedIndex >= 0
                ? states[EditState.SelectedIndex] : current.State;
            var draft = new ObservableProject(new Project
            {
                Id = current.Id, State = state,
                Name = Value(EditName, current.Name),
                Number = Value(EditNumber, current.Number),
                ClientFirstName = Value(EditClientFirstName, current.ClientFirstName),
                ClientSurname = Value(EditClientSurname, current.ClientSurname),
                ClientPhone = Value(EditClientPhone, current.ClientPhone),
                ClientEmail = Value(EditClientEmail, current.ClientEmail),
                ConstructionStreet = Value(EditConstructionStreet, current.ConstructionStreet),
                ConstructionPostalCode = Value(EditConstructionPostalCode, current.ConstructionPostalCode),
                ConstructionCity = Value(EditConstructionCity, current.ConstructionCity),
            });
            if (!changed && state == current.State) return true;
            var errors = new System.Collections.Generic.List<string>();
            void Check(string name, string before, string after)
            {
                if (before != after)
                    foreach (var error in draft.GetErrors(name))
                        errors.Add(error.ErrorMessage ?? name);
            }
            Check(nameof(current.Name), current.Name, draft.Name);
            Check(nameof(current.Number), current.Number, draft.Number);
            Check(nameof(current.ClientPhone), current.ClientPhone, draft.ClientPhone);
            if (errors.Count > 0) return Failed(string.Join(Environment.NewLine, errors));
            SecondaryButtonText = "";
            SaveStatus.Text = resources.GetString("ProjectEdit_Saving");
            if (!await projects.UpdateAsync(draft))
                return Failed(resources.GetString("ProjectView_AppBar_WriteFailed"));
            current.Name = draft.Name;
            current.Number = draft.Number;
            current.ClientFirstName = draft.ClientFirstName;
            current.ClientSurname = draft.ClientSurname;
            current.ClientPhone = draft.ClientPhone;
            current.ClientEmail = draft.ClientEmail;
            current.ConstructionStreet = draft.ConstructionStreet;
            current.ConstructionPostalCode = draft.ConstructionPostalCode;
            current.ConstructionCity = draft.ConstructionCity;
            current.State = state;
            SaveStatus.Text = resources.GetString("ProjectEdit_Saved");
            return true;
        }
        finally { writes.Release(); }
    }

    private bool Failed(string message)
    {
        SaveStatus.Text = message;
        SecondaryButtonText = resources.GetString("ProjectEdit_Discard");
        return false;
    }
}
