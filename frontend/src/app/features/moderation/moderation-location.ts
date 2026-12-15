import { Injectable } from '@angular/core';
import { ParamMap } from '@angular/router';
import { ACTIONS, CASE_STATES, CONTENT_TYPES, PRIORITIES, SOURCES } from './moderation-labels';

export interface QueueFilters {
  page: number;
  status: string;
  priority: string;
  contentType: string;
  source: string;
  appealsOnly: string;
}

export function readQueueFilters(params?: ParamMap): QueueFilters {
  const option = (name: string, values: Record<string, string>) => {
    const value = params?.get(name) ?? '';
    return Object.hasOwn(values, value) ? value : '';
  };
  const page = Number(params?.get('page'));
  const appealsOnly = params?.get('appealsOnly') === 'true' ? 'true' : '';
  return {
    page: Number.isSafeInteger(page) && page >= 1 ? page : 1,
    status: appealsOnly ? '' : option('status', CASE_STATES),
    priority: option('priority', PRIORITIES),
    contentType: option('contentType', CONTENT_TYPES),
    source: option('source', SOURCES),
    appealsOnly,
  };
}

export function queueParams(filters: QueueFilters) {
  const { page, status, priority, contentType, source, appealsOnly } = filters;
  return {
    page: page > 1 ? page : null,
    status: status || null,
    priority: priority || null,
    contentType: contentType || null,
    source: source || null,
    appealsOnly: appealsOnly || null,
  };
}

@Injectable({ providedIn: 'root' })
export class ModerationReturn {
  last: { id: string; row: number } | undefined;
  auditDecision: string | undefined;
}

export function readAuditFilters(params?: ParamMap) {
  const read = (key: string) => params?.get(key) ?? '';
  const page = Number(read('page'));
  const action = read('action');
  const source = read('source');
  const actorId = read('actorId');
  const caseId = read('caseId');
  const from = read('from');
  const to = read('to');
  const isDate = (value: string) => /^\d{4}-\d{2}-\d{2}$/.test(value);
  const validRange = !(from && to && from > to);
  return {
    page: Number.isSafeInteger(page) && page >= 1 ? page : 1,
    action: Object.hasOwn(ACTIONS, action) ? action : '',
    actorId: /^[1-9]\d{0,9}$/.test(actorId) ? actorId : '',
    caseId: /^[1-9]\d{0,18}$/.test(caseId) ? caseId : '',
    from: validRange && isDate(from) ? from : '',
    to: validRange && isDate(to) ? to : '',
    source: Object.hasOwn(SOURCES, source) ? source : '',
  };
}

export function auditParams(filters: ReturnType<typeof readAuditFilters>) {
  return {
    ...Object.fromEntries(Object.entries(filters).filter(([, value]) => value !== '')),
    page: filters.page > 1 ? filters.page : null,
  };
}
