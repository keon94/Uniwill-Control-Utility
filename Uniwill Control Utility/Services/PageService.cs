using System;
using System.Windows;
using Wpf.Ui.Abstractions;

namespace Uniwill_Control_Utility.Services
{
    public class PageService : INavigationViewPageProvider
    {
        private readonly IServiceProvider _serviceProvider;

        // Cached until Power Boost changes. Every other page is the container's own: Adaptive
        // must be, as the instance built at startup is the one that detects games.
        private Views.Pages.Presets? _presetsInstance;

        public PageService(IServiceProvider serviceProvider)
        {
            _serviceProvider = serviceProvider;
        }

        /// <summary>
        /// Call when Power Boost mode is toggled: the next navigation to Presets creates a
        /// fresh instance. Adaptive re-reads its limits whenever it is shown.
        /// </summary>
        public void InvalidatePresetsPage()
        {
            _presetsInstance = null;
        }

        public object? GetPage(Type pageType)
        {
            if (!typeof(FrameworkElement).IsAssignableFrom(pageType))
                throw new InvalidOperationException("The page should be a WPF control.");

            // Presets — reuse cached instance unless invalidated
            if (pageType == typeof(Views.Pages.Presets))
            {
                if (_presetsInstance == null)
                {
                    var logger = _serviceProvider.GetService(typeof(Microsoft.Extensions.Logging.ILogger<Views.Pages.Presets>)) as Microsoft.Extensions.Logging.ILogger<Views.Pages.Presets>;
                    var navRequest = _serviceProvider.GetService(typeof(Services.PresetsNavigationRequest)) as Services.PresetsNavigationRequest;
                    var deviceApplier = _serviceProvider.GetService(typeof(Services.DeviceApplier)) as Services.DeviceApplier;
                    var qKeyButton = _serviceProvider.GetService(typeof(Services.QKeyButtonService)) as Services.QKeyButtonService;
                    _presetsInstance = new Views.Pages.Presets(logger!, navRequest!, deviceApplier, qKeyButton!);
                }
                return _presetsInstance;
            }

            return _serviceProvider.GetService(pageType);
        }
    }
}
