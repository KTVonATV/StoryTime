# Usability, devices and accessibility

For anything a person sees or uses. Check before the merge and again on the test site. This is part of
[DEVELOPMENT_WORKFLOW.md](DEVELOPMENT_WORKFLOW.md).

Many people who use this site are older. Check each changed page in normal mode and in elder mode (Settings → Accessibility
& elder mode).

## Usability

- A clear next step, plain words, and separate loading, empty, error and success states.
- Errors say how to fix them and keep what was typed.
- Full prices and terms are shown before anyone commits.
- Anything that can't be undone asks first.
- It looks and behaves like the rest of the site. Reuse the components in `src/StoryTime.Web/Components/Shared` and the
  styles in `wwwroot/app.css`.

## Phone, tablet and computer

- Check 360 × 740, 390 × 844, 768 × 1024, 1024 × 768 and 1440 × 900, and the widths between them.
- Nothing is cut off or scrolls sideways.
- Everything works by touch, without hovering.
- Buttons are at least 44 × 44 pixels on phones and tablets. `app.css` has `--target-min` for this.
- Fields bring up the right keyboard.
- Check Chrome and Safari's engine (WebKit), and say whether the device was real or simulated.
- For interviews, also check what happens when the microphone is blocked, missing or refused.

## Accessibility (ADA)

Aim for WCAG 2.2, levels A and AA.

- Run axe or Lighthouse on each changed page, including open dialogs and error messages. The repository has no automatic
  check for this yet, so run it by hand and put the result in the pull request.
- Use the page with only the keyboard: everything is reachable, the focus is always visible, and dialogs hold and return it.
- Check what a screen reader gets: page title, headings in order, labels on every field, names on icon buttons,
  descriptions on useful photos, and announced errors.
- Text contrast is at least 4.5 to 1, or 3 to 1 for large text, icons and field borders. Color is never the only signal.
- It works at 200% zoom, and without sideways scrolling at 400% except in tables, maps and calendars. Movement respects the
  "reduce motion" setting.
- Dragging has a click or tap alternative. Sign-in allows password managers and pasting. Nobody enters the same information
  twice.
- Never claim that the site is "ADA compliant" or "certified". Say what was checked.
