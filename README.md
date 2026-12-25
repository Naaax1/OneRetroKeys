# RetroKeys

**A lightweight retro on-screen keyboard for Windows by n13.**

RetroKeys is a tiny, portable, always-on-top keyboard inspired by old-school trainer and terminal interfaces. It is designed to work without taking focus away from the app you are typing in.

![RetroKeys 3.7 preview](screenshot.png)

## Features

- Russian and English layouts (switches the Windows input language).
- One-click punctuation, question mark, space, Enter, Shift and Backspace.
- Hold Backspace for repeat deletion; it stops on release or focus change.
- MIC opens Windows voice typing (Win+H); ON/OFF mutes or unmutes the default microphone.
- Search button restores the last recognized accessible search field, including in another open window when supported.
- Resize using the lower-right corner or the + / - buttons. Drag the title to move it.
- No installer, no startup service, no account, and no telemetry.

## Accessibility

RetroKeys may help people who use a computer with one hand, whether because of a disability, an injury, or personal preference. Its resizable on-screen keys and Windows voice typing shortcut can make everyday typing easier using a mouse. Accessibility feedback and suggestions are welcome.

## Download

Download **RetroKeys.exe** from the [latest release](../../releases/latest) and run it. A standard Windows 10 or 11 installation with .NET Framework 4.x is the target environment. Tested on Windows 11; compatibility with all other versions, apps and keyboard layouts is not guaranteed. The binary is unsigned.

Click an input field in the desired application, then use RetroKeys. The search button works only if Windows accessibility APIs can identify the field while RetroKeys is running and the field is still available. Windows voice typing may require supported language settings, microphone access and an Internet connection.

## Privacy

RetroKeys sends input only after you click its keys. It remembers the last recognized search control in memory, not the contents of search queries. It does not record keyboard input, microphone audio or clipboard contents. The mute button changes the default capture endpoint's mute state only when clicked. Windows voice typing itself is handled by Windows and is subject to Microsoft's settings and privacy terms.

## Build from source

On Windows with .NET Framework 4.x installed, run the supplied build script from PowerShell:

    powershell -File .\build.ps1

It compiles RetroKeys.cs with the Windows .NET Framework C# compiler, embeds the icon and runs a self-test. The executable is placed in dist\RetroKeys.exe. The self-test checks layout, features and resize geometry without typing into your apps or changing your microphone state.

## Русский

RetroKeys — компактная экранная клавиатура в стиле ретро-программ 1990-х и 2000-х. Русская и английская раскладки, знаки препинания, автоповтор удаления, голосовой ввод, управление основным микрофоном, возврат к последнему распознанному полю поиска и изменение размера. Скачайте EXE из Releases, установка не требуется на поддерживаемой системе.

### Доступность

RetroKeys может быть полезна людям, которые пользуются компьютером одной рукой, в том числе из-за травмы или ограниченной подвижности. Экранные клавиши с регулируемым размером и быстрый доступ к голосовому вводу Windows могут упростить набор текста мышью. Будем рады отзывам и предложениям по улучшению доступности.

## License

MIT. Interface design and app concept by n13. Contributions and suggestions are welcome.