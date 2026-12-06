// Wire contracts of the gateway (Ocelot) endpoints. Property names are camelCase (ASP.NET Core default).

export interface Product {
  id: string;
  name: string;
  category: string;
  summary: string;
  description: string;
  imageFile: string;
  price: number;
}

export interface ShoppingCartItem {
  quantity: number;
  color: string;
  /** Unit price AFTER the discount that Basket.API applied. */
  price: number;
  productId: string;
  productName: string;
}

export interface ShoppingCart {
  userName: string;
  items: ShoppingCartItem[];
  totalPrice: number;
}

export interface BasketCheckout {
  userName: string;
  totalPrice: number;
  firstName: string;
  lastName: string;
  emailAddress: string;
  addressLine: string;
  country: string;
  state: string;
  zipCode: string;
  cardName: string;
  cardNumber: string;
  expiration: string;
  cvv: string;
  paymentMethod: number;
}

export interface Order extends BasketCheckout {
  id: number;
}

export interface Coupon {
  id: number;
  productName: string;
  description: string;
  amount: number;
}

export interface ExtendedBasketItem extends ShoppingCartItem {
  category?: string;
  summary?: string;
  description?: string;
  imageFile?: string;
}

export interface ShoppingSummary {
  userName: string;
  basketWithProducts: { userName: string; items: ExtendedBasketItem[]; totalPrice: number };
  orders: Order[];
}

export interface HealthEntry {
  status: "Healthy" | "Degraded" | "Unhealthy";
  durationMs: number;
  description?: string | null;
  error?: string | null;
}

export interface HealthReport {
  status: "Healthy" | "Degraded" | "Unhealthy";
  totalDurationMs: number;
  entries: Record<string, HealthEntry>;
}

export const PAYMENT_METHODS: Record<number, string> = {
  1: "Credit card",
  2: "Debit card",
  3: "PayPal",
};
