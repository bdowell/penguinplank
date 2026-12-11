# Requirements Document

## Introduction

The Settings page (`/settings`, Owner only, `Pages/Placeholders/SettingsEditor.razor`) lists eight business settings in one long column of full-width inputs. This change groups them by category, shows media sizes in MB, uses the existing timezone dropdown, narrows the inputs, and states on each field whether the app applies it today. It changes the browser client only: the API, the `UpdateBusinessSettingsContract` and the stored values are unchanged, and the page still saves all settings with one request and one version token.

Verified in code: only `DefaultRecipeWastePercent` is read outside the settings feature (by `Pages/Costing/LumberCosting.razor`). Labor rate, overhead rate, dimension unit and the media thresholds are stored but not applied.

## Glossary

- **Settings_Page**: the `/settings` page and its `SettingsEditor` component.
- **Settings_Group**: a titled card holding related settings.
- **Size_Field**: an input that shows a byte value in megabytes (1 MB = 1,048,576 bytes).

## Requirements

### Requirement 1: Group settings by category

**User Story:** As the Owner, I want related settings grouped, so that I can find a setting quickly.

#### Acceptance Criteria

1. THE Settings_Page SHALL show three Settings_Groups in this order: "Region and units" (timezone, currency, default dimension unit), "Costing defaults" (default labor rate, default overhead rate, default recipe waste) and "Media uploads" (image and video size warning thresholds).
2. THE Settings_Page SHALL give each Settings_Group a heading and an accessible group name.
3. WHILE the screen is 992 px or wider, THE Settings_Page SHALL place the Settings_Groups in two columns, and below that width it SHALL stack them in one column.
4. THE Settings_Page SHALL keep one form with one "Save settings" button that saves every setting in one request with the loaded version token.
5. WHILE a save is running or the settings must be reloaded, THE Settings_Page SHALL disable every input in every Settings_Group.
6. THE Settings_Page SHALL keep the existing input ids, the loading, error, saved and stale-version messages, and the "Reload settings" button.

### Requirement 2: Media sizes in megabytes

**User Story:** As the Owner, I want upload sizes in MB, so that I do not have to read byte counts.

#### Acceptance Criteria

1. THE Settings_Page SHALL show the image and video size warning thresholds as Size_Fields labelled in MB.
2. THE Settings_Page SHALL show a whole number of MB without decimals (20971520 bytes shows as 20) and any other value rounded to two decimals.
3. WHEN the Owner saves, THE Settings_Page SHALL send each threshold in bytes, rounded to the nearest byte.
4. WHERE the Owner did not change a Size_Field, THE Settings_Page SHALL send the byte value exactly as loaded, so rounding never changes a stored value.
5. IF a Size_Field is empty, zero, negative or below one byte when converted, THEN THE Settings_Page SHALL refuse to save and SHALL say which field needs a value.

### Requirement 3: Timezone dropdown and input sizing

**User Story:** As the Owner, I want to pick a timezone from a list and see compact inputs, so that I avoid typing errors and the form is easy to scan.

#### Acceptance Criteria

1. THE Settings_Page SHALL show the timezone as a dropdown built with the same `TimezoneOptions` list the Event form uses.
2. THE Settings_Page SHALL keep the saved timezone selectable even when it is not in the common list.
3. THE Settings_Page SHALL size each input to its content (for example a short field for the 3-letter currency code) instead of the full page width.
4. THE Settings_Page SHALL show the recipe waste input with a "%" suffix and each size field with an "MB" suffix.

### Requirement 4: Say what each setting does today

**User Story:** As the Owner, I want to know which settings take effect, so that I am not surprised when a change does nothing yet.

#### Acceptance Criteria

1. THE Settings_Page SHALL show a short help text under each setting, linked to its input with `aria-describedby`.
2. THE Settings_Page SHALL state that the default recipe waste applies to new recipe parts.
3. THE Settings_Page SHALL state for each setting that the app stores but does not yet apply that it is "saved for later use and not applied yet".
4. THE Settings_Page SHALL replace the current long introduction with one short sentence.

### Requirement 5: Verification

**User Story:** As the Owner, I want tests for the page, so that later changes do not break saving settings.

#### Acceptance Criteria

1. THE Settings_Page SHALL have unit tests for the MB and byte conversion, including the unchanged-value rule.
2. THE Settings_Page SHALL have component tests for the three groups, the timezone dropdown, MB display and saving, the help texts, and the stale-version disable.
3. THE change SHALL keep the format check, the warnings-as-errors build and all existing unit tests passing.

