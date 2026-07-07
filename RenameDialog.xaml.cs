using System.Windows;
using deskdock.Helpers;

namespace deskdock
{
    public partial class RenameDialog : Window
    {
        public string ItemName { get; private set; } = string.Empty;

        public RenameDialog(string currentName)
        {
            InitializeComponent();
            TxtName.Text = currentName;
            TxtName.Focus();
            TxtName.SelectAll();
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(TxtName.Text))
            {
                ItemName = TxtName.Text.Trim();
                DialogResult = true;
            }
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
