const pathOf = name => {
  const parts = name.split(".");
  if (parts.some(p => !p || ["__proto__", "prototype", "constructor"].includes(p))) throw new Error("[live] Invalid property path");
  return parts;
};
const keyOf = (value, key) => value != null && !Object.hasOwn(value, key) ? Object.keys(value).find(k => k.toLowerCase() === key.toLowerCase()) ?? key : key;
const readPath = (data, parts) => parts.reduce((value, part) => value?.[keyOf(value, part)], data);
const writePath = (data, parts, value) => {
  const parent = readPath(data, parts.slice(0, -1));
  if (parent == null) throw new Error("[live] Cannot bind through a null value");
  parent[keyOf(parent, parts.at(-1))] = value;
};

export { pathOf, readPath, writePath };

export const equal = (a, b) => JSON.stringify(a) === JSON.stringify(b);
