// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
declare const StationFeedback: {
  decide(verb:string, description:string, kind?:'danger'|'near'|'copy'|'normal'|'discard'):Promise<boolean>
  toast(message:string):void
  readonly pending:boolean
}
