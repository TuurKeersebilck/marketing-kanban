/** How values look in the ticket panel's properties: plain text at rest, a control on hover and focus. */

/** On a ghost button. */
export const valueClass = "-ml-2 h-auto min-h-8 max-w-full justify-start gap-2 px-2 py-1 font-normal";

/** On a SelectTrigger: no border or shadow at rest, the chevron only when it is being used. */
export const selectValueClass = [
  "-ml-2 h-8 w-auto max-w-full gap-2 border-transparent bg-transparent px-2 shadow-none hover:bg-accent dark:bg-transparent dark:hover:bg-accent/60",
  "data-[state=open]:bg-accent disabled:cursor-default disabled:opacity-100",
  "[&>svg:last-child]:opacity-0 hover:[&>svg:last-child]:opacity-50 focus-visible:[&>svg:last-child]:opacity-50 data-[state=open]:[&>svg:last-child]:opacity-50 disabled:[&>svg:last-child]:hidden",
];

/** On an Input. */
export const inputValueClass =
  "-ml-2 h-8 border-transparent bg-transparent px-2 shadow-none hover:bg-accent focus-visible:bg-card disabled:cursor-default disabled:opacity-100 dark:bg-transparent dark:hover:bg-accent/60";

/** With inputValueClass, on a date Input. */
export const dateValueClass =
  "w-auto shrink-0 [&::-webkit-calendar-picker-indicator]:opacity-40 hover:[&::-webkit-calendar-picker-indicator]:opacity-70 dark:[&::-webkit-calendar-picker-indicator]:invert";
