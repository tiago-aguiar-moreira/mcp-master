const dateTime = new Intl.DateTimeFormat("pt-BR", { dateStyle: "short", timeStyle: "short" });
const time = new Intl.DateTimeFormat("pt-BR", { hour: "2-digit", minute: "2-digit", second: "2-digit" });
const day = new Intl.DateTimeFormat("pt-BR", { day: "2-digit", month: "2-digit" });

const isToday = (d) => d.toDateString() === new Date().toDateString();

// "hoje, 10:42" ou "08/11/2026, 10:42".
export function formatWhen(value) {
  if (!value) return null;
  const d = new Date(value);
  return isToday(d) ? `hoje, ${time.format(d).slice(0, 5)}` : dateTime.format(d);
}

// Horário com segundos; inclui o dia quando não é hoje.
export function formatLogTime(value) {
  const d = new Date(value);
  return isToday(d) ? time.format(d) : `${day.format(d)} ${time.format(d)}`;
}

// JSON indentado quando o texto é JSON válido; senão devolve o texto como veio.
export function prettyJson(text) {
  if (text == null || text === "") return "";
  try {
    return JSON.stringify(JSON.parse(text), null, 2);
  } catch {
    return text;
  }
}
