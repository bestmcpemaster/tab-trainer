using System;
using System.Windows;
using System.Windows.Controls;
using tab_trainer.Services;

namespace tab_trainer.Presentation
{
    /// <summary>
    /// Presents available capture devices in the Input menu and owns the
    /// user's current device selection. Audio capture remains owned by
    /// AudioInputService.
    /// </summary>
    public sealed class AudioInputMenuPresenter
    {
        private readonly MenuItem _selectInputDeviceMenu;
        private readonly MenuItem _refreshInputDevicesMenu;
        private readonly AudioInputService _audioInputService;

        public AudioInputMenuPresenter(
            MenuItem selectInputDeviceMenu,
            MenuItem refreshInputDevicesMenu,
            AudioInputService audioInputService)
        {
            _selectInputDeviceMenu =
                selectInputDeviceMenu ??
                throw new ArgumentNullException(
                    nameof(selectInputDeviceMenu));

            _refreshInputDevicesMenu =
                refreshInputDevicesMenu ??
                throw new ArgumentNullException(
                    nameof(refreshInputDevicesMenu));

            _audioInputService =
                audioInputService ??
                throw new ArgumentNullException(
                    nameof(audioInputService));
        }

        public int SelectedDeviceNumber { get; private set; } =
            -1;

        public string? SelectedDeviceName { get; private set; }

        public void Initialize()
        {
            _refreshInputDevicesMenu.Click +=
                RefreshInputDevicesMenu_Click;

            RefreshDevices();
        }

        public void RefreshDevices()
        {
            string? previousDeviceName =
                SelectedDeviceName;

            try
            {
                _audioInputService.RefreshInputDevices();

                int selectedDeviceNumber =
                    FindDeviceNumber(
                        previousDeviceName);

                if (selectedDeviceNumber < 0)
                {
                    selectedDeviceNumber =
                        _audioInputService
                            .FindPreferredDeviceIndex();
                }

                SelectDevice(
                    selectedDeviceNumber);

                BuildDeviceMenu();
            }
            catch (Exception exception)
            {
                SelectedDeviceNumber = -1;
                SelectedDeviceName = null;

                _selectInputDeviceMenu.Header =
                    "Select Input Device...";

                _selectInputDeviceMenu.ToolTip =
                    exception.Message;

                ShowUnavailableItem(
                    "Input devices unavailable");
            }
        }

        private int FindDeviceNumber(
            string? deviceName)
        {
            if (string.IsNullOrWhiteSpace(
                    deviceName))
            {
                return -1;
            }

            for (int deviceNumber = 0;
                 deviceNumber <
                 _audioInputService.InputDevices.Count;
                 deviceNumber++)
            {
                if (string.Equals(
                        _audioInputService
                            .InputDevices[deviceNumber]
                            .ProductName,
                        deviceName,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return deviceNumber;
                }
            }

            return -1;
        }

        private void BuildDeviceMenu()
        {
            _selectInputDeviceMenu.Items.Clear();
            _selectInputDeviceMenu.ToolTip = null;

            if (_audioInputService.InputDevices.Count == 0)
            {
                ShowUnavailableItem(
                    "No input devices found");

                return;
            }

            for (int deviceNumber = 0;
                 deviceNumber <
                 _audioInputService.InputDevices.Count;
                 deviceNumber++)
            {
                string deviceName =
                    _audioInputService
                        .InputDevices[deviceNumber]
                        .ProductName;

                MenuItem deviceMenuItem =
                    new()
                    {
                        Header = deviceName,
                        Tag = deviceNumber,
                        IsCheckable = true,
                        IsChecked =
                            deviceNumber ==
                            SelectedDeviceNumber
                    };

                deviceMenuItem.Click +=
                    InputDeviceMenuItem_Click;

                _selectInputDeviceMenu.Items.Add(
                    deviceMenuItem);
            }
        }

        private void ShowUnavailableItem(
            string message)
        {
            _selectInputDeviceMenu.Items.Clear();

            _selectInputDeviceMenu.Items.Add(
                new MenuItem
                {
                    Header = message,
                    IsEnabled = false
                });
        }

        private void InputDeviceMenuItem_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (sender is not MenuItem menuItem ||
                menuItem.Tag is not int deviceNumber)
            {
                return;
            }

            SelectDevice(deviceNumber);
            UpdateCheckedDevice();
        }

        private void SelectDevice(
            int deviceNumber)
        {
            if (deviceNumber < 0 ||
                deviceNumber >=
                _audioInputService.InputDevices.Count)
            {
                SelectedDeviceNumber = -1;
                SelectedDeviceName = null;

                _selectInputDeviceMenu.Header =
                    "Select Input Device...";

                return;
            }

            SelectedDeviceNumber = deviceNumber;

            SelectedDeviceName =
                _audioInputService
                    .InputDevices[deviceNumber]
                    .ProductName;

            _selectInputDeviceMenu.Header =
                $"Input Device: {SelectedDeviceName}";
        }

        private void UpdateCheckedDevice()
        {
            foreach (object item in
                     _selectInputDeviceMenu.Items)
            {
                if (item is MenuItem menuItem &&
                    menuItem.Tag is int deviceNumber)
                {
                    menuItem.IsChecked =
                        deviceNumber ==
                        SelectedDeviceNumber;
                }
            }
        }

        private void RefreshInputDevicesMenu_Click(
            object sender,
            RoutedEventArgs e)
        {
            RefreshDevices();
        }
    }
}
