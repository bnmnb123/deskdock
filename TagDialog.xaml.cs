using System.Windows;
using System.Windows.Input;

namespace deskdock
{
    public partial class TagDialog : Window
    {
        /// <summary>The final tag string after the user saves (comma-separated).</summary>
        public string TagString { get; private set; } = string.Empty;

        public TagDialog(string itemName, string currentTags)
        {
            InitializeComponent();
            ItemNameText.Text = $"Item: {itemName}";
            TxtTags.Text = currentTags;
            Loaded += (_, _) =>
            {
                TxtTags.Focus();
                TxtTags.SelectAll();
            };
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            TagString = TxtTags.Text.Trim();
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
            }
        }
    }
}
