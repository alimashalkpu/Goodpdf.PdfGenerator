using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Diagnostics;
using System.Diagnostics;
namespace AppISP.Service
{
    // Service responsible for generating PDFs from Razor views
    public class PdfGeneratorService
    {
        private readonly IRazorViewEngine _viewEngine;
        private readonly ITempDataProvider _tempDataProvider;
        private readonly IActionContextAccessor _actionContextAccessor;
        private readonly IWebHostEnvironment _webHostEnvironment;
        private readonly PdfGeneratorOptions _options;

        public PdfGeneratorService (
            IRazorViewEngine viewEngine,
            ITempDataProvider tempDataProvider,
            IActionContextAccessor actionContextAccessor,
            IWebHostEnvironment webHostEnvironment,
            IOptions<PdfGeneratorOptions> options)
        {
            _viewEngine = viewEngine;
            _tempDataProvider = tempDataProvider;
            _actionContextAccessor = actionContextAccessor;
            _webHostEnvironment = webHostEnvironment;
            _options = options.Value;
        }

        // Main method to generate a PDF from a Razor view asynchronously
        public async Task<byte[]> GeneratePdfFromViewAsync (string viewPath,ViewDataDictionary viewData,string orientation = "portrait")
        {
            // Render the view to an HTML string
            var html = await RenderViewToStringAsync(viewPath,viewData);

            // Convert the HTML string to a PDF and return the result
            return await ConvertHtmlToPdfAsync(html,orientation);
        }

        // Helper method to render a Razor view into a string with the provided ViewData
        private async Task<string> RenderViewToStringAsync (string viewPath,ViewDataDictionary viewData)
        {
            var actionContext = _actionContextAccessor.ActionContext;

            // Ensure ActionContext is available for rendering
            if (actionContext == null)
            {
                throw new InvalidOperationException("ActionContext is null. Ensure the context is properly injected.");
            }

            using var sw = new StringWriter();
            // Try to get the Razor view from the view engine
            var viewEngineResult = _viewEngine.GetView(executingFilePath: null,viewPath,isMainPage: true);

            // If the view is not found, throw an exception
            if (!viewEngineResult.Success)
            {
                throw new InvalidOperationException($"Couldn't find view at path {viewPath}. Searched locations: {string.Join(", ",viewEngineResult.SearchedLocations)}");
            }

            // Create the ViewContext and render the view into the StringWriter
            var viewContext = new ViewContext(
                actionContext,
                viewEngineResult.View,
                viewData,
                new TempDataDictionary(actionContext.HttpContext,_tempDataProvider),
                sw,
                new HtmlHelperOptions()
            );

            await viewEngineResult.View.RenderAsync(viewContext);

            // Return the rendered HTML as a string
            return sw.ToString();
        }

        // Method to convert the rendered HTML string to a PDF asynchronously
        private async Task<byte[]> ConvertHtmlToPdfAsync (string html,string orientation)
        {
            // Create temporary files for HTML and PDF
            var pdfFilePath = Path.GetTempFileName() + ".pdf";
            var htmlFilePath = Path.GetTempFileName() + ".html";

            try
            {
                // Write the HTML content to a temporary HTML file
                await File.WriteAllTextAsync(htmlFilePath,html);

                // Define the path to the wkhtmltopdf executable (this may vary by environment)
                string basePath = _webHostEnvironment.ContentRootPath;
                //string tempPath = $"{basePath}\\wwwroot\\plugins\\wkhtmltopdf\\bin\\wkhtmltopdf.exe";
                // Determine wkhtmltopdf path
                string wkhtmlPath = _options.WkhtmltopdfPath;

                // Support both relative and absolute paths
                if (!string.IsNullOrWhiteSpace(wkhtmlPath))
                {
                    // If the path is relative, make it project-based
                    if (!Path.IsPathRooted(wkhtmlPath))
                    {
                        wkhtmlPath = Path.Combine(_webHostEnvironment.ContentRootPath,wkhtmlPath);
                    }
                }
                else
                {
                    // fallback default path if nothing configured
                    wkhtmlPath = Path.Combine(_webHostEnvironment.ContentRootPath,"wwwroot","plugins","wkhtmltopdf","bin","wkhtmltopdf.exe");
                }

                if (!File.Exists(wkhtmlPath))
                    throw new FileNotFoundException($"wkhtmltopdf not found at: {wkhtmlPath}");
                // Set up the process start info to call wkhtmltopdf to convert the HTML file to a PDF
                var processStartInfo = new ProcessStartInfo
                {
                    FileName = @"" + wkhtmlPath, // Correct path to wkhtmltopdf executable
                    Arguments = $"--enable-local-file-access --margin-top 5 --margin-bottom 5 --orientation {orientation} \"{htmlFilePath}\" \"{pdfFilePath}\"",
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                // Start the process and capture any errors
                using (var process = Process.Start(processStartInfo))
                {
                    var error = await process.StandardError.ReadToEndAsync();
                    process.WaitForExit();

                    // Check the exit code and throw an exception if there was an error in PDF generation
                    if (process.ExitCode != 0)
                    {
                        throw new Exception($"PDF generation failed with exit code {process.ExitCode}. Error: {error}");
                    }
                }

                // Return the generated PDF as a byte array
                return await File.ReadAllBytesAsync(pdfFilePath);
            }
            finally
            {
                // Clean up temporary files after the process is complete
                File.Delete(htmlFilePath);
                File.Delete(pdfFilePath);
            }
        }
    }

    public static class ServiceCollectionExtensions
    {
        public static IServiceCollection AddPdfGenerator (this IServiceCollection services,IConfiguration configuration)
        {
            // Load PdfGenerator settings from appsettings.json
            services.Configure<PdfGeneratorOptions>(configuration.GetSection("PdfGenerator"));

            services.AddSingleton<IActionContextAccessor,ActionContextAccessor>();
            services.AddScoped<PdfGeneratorService>();

            return services;
        }
    }


    public class PdfGeneratorOptions
    {
        /// <summary>
        /// Path to wkhtmltopdf.exe — can be absolute or relative to the project root.
        /// </summary>
        public string WkhtmltopdfPath { get; set; } = string.Empty;

        /// <summary>
        /// Default page orientation (portrait or landscape)
        /// </summary>
        public string DefaultOrientation { get; set; } = "portrait";
    }
}
