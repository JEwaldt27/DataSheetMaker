using System.Text;
using System.Windows;

namespace DataSheetMaker   // <-- your namespace
{
    public partial class App : Application
    {
        public App()
        {
            // Enable legacy encodings like Windows-1252 for PdfSharp
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }
    }
}
