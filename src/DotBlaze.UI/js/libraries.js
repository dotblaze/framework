import DOMPurify from "dompurify";
import flatpickr from "flatpickr";
import * as marked from "marked";
import Quill from "quill";
import Sortable from "sortablejs";
import TurndownService from "turndown";

// Panel fields and application extensions also use these browser globals.
Object.assign(window, { DOMPurify, flatpickr, marked, Quill, Sortable, TurndownService });
