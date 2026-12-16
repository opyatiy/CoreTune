# Каталоги и источники CoreTune 4.3

Снимок подготовили CoreTune contributors 16 декабря 2026 года. Редактируемые данные лежат в CoreTune/Catalog. Для обычной сборки сеть нужна только для восстановления пакетов NuGet. Для редактирования каталога вручную внешние репозитории не нужны.

- [PairFree](https://github.com/Omega-Destroyer/PairFree/tree/b105387648619880d4899e63553beef0595b3423) от Omega-Destroyer и [участников](https://github.com/Omega-Destroyer/PairFree/blob/b105387648619880d4899e63553beef0595b3423/CONTRIBUTORS.md). Условия данных GPL-3.0-or-later. CoreTune распространяет свою обработанную версию по GPL-3.0-only. Использованы названия устройств, варианты имён, числовые поля совместимости, документация и примеры сообщений в data и docs. Таблицы сокращены, переформатированы и дополнены. Реализация на C# написана для Windows. Код Android не включён.
- [AutoEq](https://github.com/jaakkopasanen/AutoEq/tree/7ae0f56d53074872b028649617a22bbb4232feb7) от Jaakko Pasanen, лицензия MIT. Из каталога results взяты численные параметры FixedBandEQ с Q 1,41 и основной результат по индексу. Идентификатор источника соответствует пути внутри results. Запись в AutoEq.json содержит имя, источник, предусиление, десять усилений и флаг предпочтительного результата. Числа выражены в десятых долях дБ. Необработанные измерения, изображения и приложения сюда не входят.
- Структура объявлений AirPods сверялась с [описанием протокола](https://github.com/fischejo/airpods-notify/blob/master/doc/proximity_protocol.md) и [AirPodsTray](https://github.com/ahmadashwah/AirPodsTray). Использованы сведения о полях пакетов.
- Jbl.json сопоставляет название с флагами общей батареи и управления шумом, за которыми идут числовые PID. Soundcore.json сопоставляет код с признаком двух батарей, шкалой заряда, позицией и шкалой кейса и позицией режимов. Значение −1 в позициях отключает соответствующую функцию.

## Системный звук и AirPods

Полный выпуск содержит [Equalizer APO 1.4.2](https://sourceforge.net/projects/equalizerapo/files/1.4.2/). Контрольные суммы исходников и установщика зафиксированы в Tools/bundle.py. Проверка привязки выхода и состояния эффектов сверена с DeviceAPOInfo.cpp, заводской профиль с Setup/config/config.txt.

Форматы локального канала и сообщений AirPods сверены с [контрактом службы WPods 0.4.5](https://github.com/FPNDev/wpods/blob/06671c10a2beb8c8179cb21a697dad31a618c5e8/src/WPods.Service/Protocol.cs), [реализацией WPods](https://github.com/FPNDev/wpods/tree/30dc36db1c45aa4dbdfea1dbe67354eba6bac6ef/src/WPods/Core) и [справочником команд LibrePods](https://github.com/librepods-org/librepods/blob/89356c08cea3db0b6b54792d9329d09a87cc85fa/docs/control_commands.md). Адаптер и имитатор сообщений для CoreTune написаны 16 декабря 2026 года. Драйверы и службы из этих проектов не распространяются с CoreTune.

## Иллюстрации

CoreTune/Art содержит 327 SVG из [набора Studio в PairFree](https://github.com/Omega-Destroyer/PairFree/tree/b105387648619880d4899e63553beef0595b3423/assets/devices), с исходными контурами и нормализованными именами. Условия исходного проекта GPL-3.0-or-later. Рисунки сделаны по изображениям изделий, метод описан в [генераторе PairFree](https://github.com/Omega-Destroyer/PairFree/blob/b105387648619880d4899e63553beef0595b3423/tools/gen_device_art.py). Каталог имён DeviceArtTable.kt использован при построении индекса. Отрисовка в CoreTune выполняется на Canvas, без направляющих исходных файлов, с собственной палитрой и зеркальным отображением второго наушника для парных рисунков.

CoreTune/Catalog/Forms.png содержит единый набор из 16 иллюстраций форм, созданный для CoreTune с помощью генератора изображений OpenAI. Artwork.json связывает каждую запись с номером иллюстрации от 0 до 15 по порядку чтения, ключом SVG, признаком парного рисунка и признаком привязки из PairFree. Для отдельных видов аксессуаров используется только контур с номером формы −1. Миниатюры и цвета приблизительны. Исходные данные для кодов цветов Galaxy Buds взяты из [GalaxyBudsClient](https://github.com/timschneeb/GalaxyBudsClient/blob/591e724/GalaxyBudsClient/Model/Constants.cs). Поле BLE сверено с [описанием сообщений Apple](https://github.com/will-ch-h/librepods-windowsbridge/blob/main/Proximity%20Pairing%20Message.md).

## Фото товаров

Загружаются во время работы программы. Фотографии и содержимое ответов магазинов не входят в дистрибутив. За выбор отвечают Devices/PhotoCatalog.cs и Devices/PhotoPixels.cs. Для части моделей используются изображения по артикулу с images.samsung.com и store.storeimages.cdn-apple.com. Пример — [страница Galaxy Buds Core](https://www.samsung.com/in/audio-sound/galaxy-buds/galaxy-buds-core-black-sm-r410nzkainu/).

Для других устройств запрашиваются товарные каталоги и варианты расцветок. Список источников включает www.qcy.com, www.qcystore.pk, us.soundcore.com, soundpeats.com, www.skullcandy.com, www.baseus.com, shokz.com, shenzhenaudio.com, www.headphonezone.in, mistore.pk, www.jbhifi.com.au, www.technomobi.co.za, www.clove.co.uk, dynsol.pk, gameonjo.com. Покупки и вход в аккаунты в приложении отсутствуют. Используются открытые карточки, в том числе [поиск товаров](https://shopify.dev/docs/api/ajax/reference/predictive-search) и [варианты изображения](https://shopify.dev/docs/api/ajax/reference/product). Выбранные изображения загружаются с cdn.shopify.com. Наличие модели, точность названий, доступность данных и адресов не гарантируются.

## Повторное получение данных

При желании создайте внутри Tools локальные клоны PairFree и AutoEq на указанных выше коммитах. Потребуются Git и Python 3.10 или новее. Для AutoEq нужны индекс репозитория и объекты Git, на Windows допустим разреженный checkout с файлом results/README.md. Для PairFree понадобятся data, assets/devices и DeviceArtTable.kt под android/app/src/main. Скрипты проверяют коммит. Их можно запустить из корня проекта с отдельным каталогом результата.

```powershell
python Tools/make_models.py artifacts/catalog
python Tools/make_eq.py artifacts/catalog
python Tools/make_art.py artifacts
```

Сравните результаты с CoreTune/Catalog перед заменой. При переходе на новую ревизию проверьте лицензии, единицы, частоты и схемы полей. Пользовательское обновление в приложении касается только дополнительных названий. Оно не меняет встроенные фильтры, оборудование и исполняемый код. См. также [условия](LEGAL.md) и [уведомления](NOTICES.txt).
