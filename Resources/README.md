# Resources

Static assets used by the application:

| Folder / file | Purpose |
|---|---|
| `logo.png` | Optional default clinic logo (overridden by `Clinics.LogoPath`). |
| `icons\` | Optional navigation icons (24x24 PNG, white glyph on transparent background). |
| `fonts\` | Optional embedded fonts (the application uses Segoe UI by default). |

The files are copied to the output folder by the project file when present.
Clinic logos are stored as a path in `dbo.Clinics.LogoPath` and are loaded at
runtime, so replacing a logo does not require a rebuild.
