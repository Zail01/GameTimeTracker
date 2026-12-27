using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace GameTimeTracker;

public partial class AddGameDialog : Window
{
    public string GameName => NameBox.Text.Trim();
    public string ExecutablePath => PathBox.Text.Trim();

    public AddGameDialog()
    {
        InitializeComponent();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog
        {
            Title = "Sélectionner l'exécutable du jeu",
            Filter = "Applications Windows (*.exe)|*.exe|Tous les fichiers (*.*)|*.*",
            CheckFileExists = true
        };
        if (picker.ShowDialog(this) != true) return;

        PathBox.Text = picker.FileName;
        if (string.IsNullOrWhiteSpace(NameBox.Text))
            NameBox.Text = Path.GetFileNameWithoutExtension(picker.FileName);
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text) || string.IsNullOrWhiteSpace(PathBox.Text))
        {
            MessageBox.Show(this, "Renseigne un nom et sélectionne un fichier .exe.",
                "Informations manquantes", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!File.Exists(PathBox.Text))
        {
            MessageBox.Show(this, "Le fichier sélectionné n'existe plus.",
                "Fichier introuvable", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        DialogResult = true;
    }
}
