<div align="center">

# PadSuite — KBM Aim Assist для Warzone

**Клавиатура и мышь с аим-ассистом геймпада в Call of Duty: Warzone**

PadSuite для Windows преобразует клавиатуру и мышь (KBM / MnK) во ввод виртуального геймпада Xbox 360. Встроенный aim assist Warzone применяется, когда игра распознаёт виртуальный геймпад и помощь в прицеливании включена.

[![Платформа](https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-18181D?style=flat-square&logo=windows&logoColor=F43F5E)](https://github.com/httpeacex/PadSuite)
[![Среда выполнения](https://img.shields.io/badge/.NET-8.0-18181D?style=flat-square&logo=dotnet&logoColor=F43F5E)](https://dotnet.microsoft.com/download/dotnet/8.0)
[![Драйвер](https://img.shields.io/badge/Driver-ViGEmBus-18181D?style=flat-square&logoColor=F43F5E)](https://github.com/nefarius/ViGEmBus)
[![Интерфейс](https://img.shields.io/badge/UI-Native%20WinForms%20GDI+-E11D48?style=flat-square)](https://github.com/httpeacex/PadSuite)

PadSuite поддерживает и обратное переназначение с геймпада на клавиатуру и мышь. Для настройки доступны Raw Input, переключаемые слои, импорт профилей reWASD и нативный 3D-интерфейс WinForms.

**[Скачать PadSuite](https://github.com/httpeacex/PadSuite/releases/latest)** · [English summary](#english-summary)

![Главное окно PadSuite](docs/screenshots/overview.png)

</div>

## Возможности

- **Клавиатура и мышь → виртуальный Xbox 360.** Относительное движение мыши через Raw Input (RIDEV_INPUTSINK), цикл отправки отчётов на таймере ожидания с частотой до 500–1000 Гц, глобальные перехватчики ввода в отдельном STA-потоке и автоматический переход на отслеживание смещения курсора.
- **Геймпад → клавиатура и мышь.** Преобразование XInput в SendInput. Кнопки, крестовину, пороги триггеров и оси стиков можно назначить на клавиши и кнопки мыши. Оба стика поддерживают аналоговое управление курсором.
- **Кривая отклика.** Семь настраиваемых точек, сглаживание монотонным сплайном PCHIP и готовые профили «Линейная», Standard⁻¹, Dynamic⁻¹ и «Точный».
- **Компенсация мёртвой зоны.** Радиальная, осевая и гибридная формы, отдельные пороги по X и Y, плавный выход из мёртвой зоны и настройка соотношения Y/X после применения кривой.
- **Фильтрация движения.** Окно оценки скорости 8–250 мс, фильтр One Euro, сглаживание переходов, ограниченный перенос импульса быстрых движений и учёт интервалов между пакетами, в том числе у мышей 2,4 ГГц.
- **Слои и импорт reWASD.** Слои активируются удержанием или нажатием. Каждый слой может менять назначения, отключать отдельные кнопки, задавать чувствительность и кривую, плавность перехода и вертикальное смещение стика при ЛКМ. Встроенный импорт файлов .rewasd (schemaVersion 3) поддерживает оба направления преобразования, слои и кривые мыши.
- **Интерфейс WinForms с отрисовкой GDI+.** Тёмное оформление окна Windows 11 через DWM, нативные полосы прокрутки, интерактивная 3D-модель геймпада для назначения кнопок, поворотные регуляторы, индикатор стика и график кривой отклика и телеметрии.

## Интерфейс

<table>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/gamepad-to-keys.png" alt="Геймпад → клавиатура и мышь" />
      <p align="center"><b>Геймпад → клавиатура и мышь</b> · Интерактивная 3D-модель, подсветка нажатий XInput и телеметрия осей</p>
    </td>
    <td width="50%">
      <img src="docs/screenshots/curve.png" alt="Кривая отклика и мёртвая зона" />
      <p align="center"><b>Кривая и мёртвая зона</b> · Семь точек PCHIP, три формы компенсации и предпросмотр</p>
    </td>
  </tr>
  <tr>
    <td colspan="2">
      <img src="docs/screenshots/layers.png" alt="Слои и назначения" />
      <p align="center"><b>Слои и назначения</b> · Несколько клавиш на действие, активация удержанием или нажатием, чувствительность и компенсация отдачи по слоям</p>
    </td>
  </tr>
</table>

## Тестирование

По отчёту автора проекта, PadSuite тестировался в Call of Duty: Warzone с клавиатурой и мышью в режиме эмуляции геймпада. Когда Warzone распознаёт виртуальный геймпад и в игре включена помощь в прицеливании (aim assist), к вводу с клавиатуры и мыши применяется встроенная помощь для геймпада.

## Установка

1. Установите [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) для Windows 10 или 11 x64.
2. Если нужен виртуальный геймпад Xbox 360, установите [ViGEmBus](https://github.com/nefarius/ViGEmBus/releases).
3. Скачайте PadSuite.exe со [страницы релиза](https://github.com/httpeacex/PadSuite/releases/latest) и запустите его.

## Сборка и запуск

Для сборки из исходников установите .NET 8 SDK. Выполните команды из корня репозитория.

~~~powershell
# Сборка в конфигурации Release
dotnet build suite\PadSuite.csproj -c Release

# Публикация одного исполняемого файла в корень репозитория
dotnet publish suite\PadSuite.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o .

# Запуск
.\PadSuite.exe
~~~

### Проверки

~~~powershell
# Регрессионные тесты ввода, фильтров, кривых, слоёв и быстрых движений мыши
dotnet run --project tests\PadSuite.InputTests\PadSuite.InputTests.csproj -c Release

# Проверка отрисовки, нажатий по элементам, захвата ввода и компоновки
.\PadSuite.exe --ui-test --log ui.log --shot shot

# Воспроизведение записанной 20-секундной трассы без создания виртуального геймпада
dotnet run --project tests\PadSuite.InputTests -c Release -- --replay diagnostics\input-latest.json replay.csv
~~~

## Структура репозитория

| Путь | Назначение |
| --- | --- |
| <code>suite/</code> | Приложение .NET 8 WinForms, обработка ввода, импорт reWASD, интерфейс GDI+ и встроенная 3D-модель геймпада |
| <code>tests/PadSuite.InputTests/</code> | Регрессионные тесты и консольный режим воспроизведения трасс |
| <code>docs/</code> | Анализ задержек ввода, спецификации интерфейса и скриншоты |
| <code>padmap/</code>, <code>dotnet/</code>, <code>feedpad/</code>, <code>src/</code> | Ранние прототипы и утилита проверки виртуального геймпада |
| <code>config.ini</code> / <code>profile.json</code> | Профили для направлений «Клавиатура и мышь → геймпад» и «Геймпад → клавиатура и мышь». Слои задаются секциями [layer.&lt;name&gt;] в config.ini |

## English summary

PadSuite is a Windows 10/11 x64 keyboard and mouse (KBM / MnK) to virtual Xbox 360 remapper for controller aim assist in Warzone. It also maps a physical gamepad to keyboard and mouse and supports Raw Input, response curves, filters, shift layers, and reWASD preset import.

The project author reports testing PadSuite in Call of Duty: Warzone with keyboard and mouse in gamepad emulation mode. When Warzone recognizes the virtual controller and in-game aim assist is enabled, the game's controller aim assist applies to the remapped input.

Download PadSuite.exe from [Releases](https://github.com/httpeacex/PadSuite/releases/latest). Install [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) and [ViGEmBus](https://github.com/nefarius/ViGEmBus/releases) if you use virtual Xbox 360 output.
