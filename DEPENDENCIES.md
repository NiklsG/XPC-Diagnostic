# Зависимости 1.1.3

| Компонент | Назначение | Лицензия |
|---|---|---|
| Microsoft.NETCore.App.Runtime.win-x64 10.0.16 | Среда исполнения | MIT |
| Microsoft.WindowsDesktop.App.Runtime.win-x64 10.0.16 | WPF, Event Log | MIT |
| System.Management 10.0.2 | WMI | MIT |
| LibreHardwareMonitorLib 0.9.6 | Датчики | MPL-2.0 |
| BlackSharp.Core 1.0.7, DiskInfoToolkit 1.1.2, RAMSPDToolkit-NDD 1.4.2 | Зависимости библиотеки | MPL-2.0 |
| HIDSharp 2.6.4 | HID | Apache-2.0 |
| System.IO.Ports 10.0.3, System.IO.FileSystem.AccessControl 5.0.0 | Компоненты .NET | MIT |
| Mono.Posix.NETStandard 1.0.0 | Транзитивная зависимость | См. ссылку на лицензию в NuGet |
| .NET SDK 10.0.405 | Только сборка | Условия Microsoft .NET SDK |

Тексты MIT и уведомления поставщиков находятся в Licenses и встроены в EXE. Открываются из настроек. Версии среды соответствуют опубликованной сборке. При сборке другим SDK проверьте версии и обновите уведомления.

Windows API и системные шрифты предоставляются Windows. Опциональная NVIDIA NVML загружается из System32, поставляется с драйвером NVIDIA на условиях NVIDIA. Дистрибутив не содержит NVML или драйверов. В приложение встроена неизменённая библиотека LibreHardwareMonitorLib. Её исходники и ссылки на исходники зависимостей приведены в Licenses/Sources.txt. Иконка создана на основе Logo.cs проекта XPC.


